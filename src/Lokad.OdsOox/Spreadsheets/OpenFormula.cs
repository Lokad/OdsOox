using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal readonly record struct CellFormula(string Expression, bool Recalculate, bool Array)
{
    public bool UsesNumberCodePoints { get; init; }
    public bool LocalReferenceArithmetic { get; init; }
    public WorksheetFormulaFeatures WorksheetFeatures { get; init; }
    public MatrixExtent? Matrix { get; init; }
}
internal enum FormulaMatchSyntax { RegularExpression, Literal, Wildcard }

// The two grammars have the same operator precedence. Tokens are translated without
// evaluating expressions or changing their grouping. Explicit frames avoid recursive parsing.
internal sealed partial class OpenFormula(SheetNames sheets, SpreadsheetFilters filters, LookupRangeNames lookupNames, bool calcProducer, ConversionContext context)
{
    public const string Namespace = "urn:oasis:names:tc:opendocument:xmlns:of:1.2";
    // Both Excel and Calc evaluate an out-of-bounds INDEX to #REF!.
    private const string ReferenceErrorFormula = "INDEX(0,2,1)";
    private const string InvalidReferenceArgument = "IF(TRUE(),0)";
    private const string InvalidReferenceArgumentFormula = "ROW(" + InvalidReferenceArgument + ")";
    private const string MissingWorksheetOperator = "This use of an unresolved worksheet with explicit reference operators has no qualified mapping.";
    private const int MaxFormulaLength = 8192;
    private const string FormulaLengthError = "A formula exceeds the XLSX 8192-character bound.";
    private const double MaxNumberLiteral = 9.99999999999999E+307;
    private const string TextJoin = "COM.MICROSOFT.TEXTJOIN";
    private const string Concat = "COM.MICROSOFT.CONCAT";
    private const string Concatenate = "CONCATENATE";
    private const string Ifs = "COM.MICROSOFT.IFS";
    private const string AuthoredAggregate = "COM.MICROSOFT.AGGREGATE";
    private const string Switch = "COM.MICROSOFT.SWITCH";
    private const string XMatch = "COM.MICROSOFT.XMATCH";
    private const string XLookup = "COM.MICROSOFT.XLOOKUP";
    private readonly List<Token> tokens = [];
    private readonly List<Frame> frames = [];
    private int characters;
    private int functions;
    private int mappedFunctions;
    private int permutationBindings;
    private int compactPermutationBindings;
    private bool hasPermutationProduct;
    private MatrixExtent? authoredMatrix;
    private bool authoredArray => authoredMatrix is not null;
    private bool arrayFormula;
    private bool requiresSingleCellArray;
    private bool WritesArrayFormula => authoredArray || arrayFormula || requiresSingleCellArray;
    private bool usesGeneratedText;
    private bool usesNumberCodePoints;
    private WorksheetFormulaFeatures worksheetFeatures;
    private bool expandedNumbers;
    private bool usesOffsetArgumentScope;
    private bool namedDefinition;
    private string? baseAddress;
    private ReferenceEnd? nameBase;
    private bool validationRange;
    private bool validationScalar;
    private Func<string?, string, string?>? validationName;
    public bool MatchingEnabled { get; set; } = true;
    public bool PartialCellMatching { get; set; }
    public bool? CaseSensitive { get; set; }
    public bool NeedsUnicodeTextPositions { get; private set; }
    public FormulaMatchSyntax MatchingSyntax { get; set; } = FormulaMatchSyntax.RegularExpression;
    public StringReferenceSyntax StringReferences { get; set; }
    public bool DateCalendarSupported { get; set; } = true;
    public int NullYear { get; set; } = 1930;
    public string? RelativeBaseSheet => nameBase?.Sheet;

    private readonly record struct ComposedSwitch(string Carrier, int Offset, int Length, string[] Arguments);

    public CellFormula? Translate(string source, string? namespaceUri, int position, bool definition, string? baseCellAddress, MatrixExtent? matrix)
    {
        tokens.Clear();
        frames.Clear();
        exactZTests.Clear();
        characters = 0;
        functions = 0;
        mappedFunctions = 0;
        permutationBindings = 0;
        compactPermutationBindings = 0;
        textSplitBindings = compactTextSplitBindings = 0;
        decliningBalanceBindings = 0;
        variableBalanceBindings = 0;
        financeIndexBindings = 0;
        scalarComparisonBindings = 0;
        deferredScalarComparisons = 0;
        deferredIndexCharacters = 0;
        deferredDateValueCharacters = 0;
        deferredPowerChoiceCharacters = 0;
        rejectedPowerChoice = false;
        expandedPowerChoiceOverlength = false;
        unqualifiedCaseComparison = false;
        requiresSingleCellArray = false;
        arrayRequiringMatrixFunction = null;
        transposesPossibleBlanks = false;
        filtersPossibleBlanks = false;
        ordinaryIndexArithmetic = false;
        hasPermutationProduct = false;
        authoredMatrix = matrix;
        arrayFormula = false;
        usesGeneratedText = false;
        usesNumberCodePoints = false;
        worksheetFeatures = WorksheetFormulaFeatures.None;
        expandedNumbers = false;
        usesOffsetArgumentScope = false;
        relativeNamedRange = null;
        namedAlias = null;
        definedOffsetAnchors = null;
        definedOffsetRanges = null;
        namedSelectorBindings = null;
        namedDefinition = definition; baseAddress = baseCellAddress; nameBase = null;
        if (namespaceUri != Namespace) { return Unsupported("The formula namespace has no implemented translation."); }
        (ComposedSwitch? Candidate, bool Seen) composedSwitch = default;
        var powerText = new PowerTextSites();
        (string? Parent, ComposedSwitch? Candidate) composedMappedSwitch = default;
        string? aggregateQuantileBlankChoice = null;
        LookupSearchChoice? lookupSearchChoice = null;
        (MappedCall? Owner, (ComposedSwitch? Candidate, bool Seen) Sites) pendingMappedSwitch = default;
        composeMatrix = source.AsSpan(position).ContainsAny(MatrixOperandFunctionNames);
        var recalculate = false;
        var usesUnicodeTextPositions = false;
        if (position < source.Length && source[position] == '=')
        {
            position++;
            if (position < source.Length && source[position] == '=') { recalculate = true; position++; }
        }
        frames.Add(new(-1, 0, 0, 0, null));
        var operand = true;
        var callSequence = 0;
        var hasComparisonSyntax = !namedDefinition && !validationScalar && !validationRange
            && source.AsSpan(position).IndexOfAny('=', '<', '>') >= 0;
        bool? hasPowerSyntax = null;
        bool? hasOffsetSyntax = null;
        bool? hasLookupSyntax = null;
        bool? hasLegacyValueLookupSyntax = null;
        bool? hasVectorLookupSyntax = null;
        bool? hasPermutationSyntax = null;
        bool? hasIndexSyntax = null;
        bool? hasComposedTextSyntax = null;
        bool? hasTextNumberSyntax = null;
        bool? hasNumeralSyntax = null;
        bool? hasErrorOrFisherSyntax = null;
        bool? hasSampleTestSyntax = null;
        bool? hasDatabaseSyntax = null;
        bool? hasTypedDatabaseSyntax = null;
        var hasSavedReferenceError = source.Contains("#REF!", StringComparison.Ordinal);
        WorksheetCountPredicate? worksheetCountPredicate = null;
        WorksheetCountUnionOperands worksheetCountUnions = default;
        WorksheetCountLogicalArgument? firstCountLogical = null;
        WorksheetCountLogicalCondition? countLogicalCondition = null;
        WorksheetCountFallback? worksheetCountFallback = null;
        (string Native, string Position)? deferredSearchPosition = null;
        (int Start, int End)? leftCountUnion = null;
        TextJoinBranch? textJoinFirst = null, textJoinSecond = null;
        var hasUnreducedArea = false;
        var absentWorksheetReferences = 0;
        var trackAbsentWorksheetChoices = source.Contains('[') && HasFunctionSyntax(source, "IFERROR(");
        var trackConditionalUnions = source.Contains('~');
        var lastErrorInspector = LastErrorInspector(source, position);
        while (position < source.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var c = source[position];
            if (c is ' ' or '\t' or '\r' or '\n') { position++; continue; }
            if (c == ')')
            {
                if (frames.Count == 1) { Invalid(); }
                var frame = frames[^1];
                if (operand && (tokens.Count != frame.Start || !frame.Function)) { Invalid(); }
                if (!FinishReferenceTerm(ref frame, absentWorksheetReferences, source.AsSpan(position))) { return Unsupported(MissingWorksheetOperator); }
                ReducePower(frame, ref callSequence, ref powerText);
                ReduceScalarComparison(frame, IsWholeFormulaGroup(frame, source.AsSpan(position)), worksheetCountPredicate, worksheetCountUnions);
                frame = CaptureFailedIndexArguments(frame);
                FinishArgument(frame, position > lastErrorInspector, hasSavedReferenceError);
                if (deferredPowerChoiceCharacters != 0 && frame.Opening == 0)
                { FinishPowerChoiceArm(frame, in powerText, source.AsSpan(position + 1).Trim(" \t\r\n").IsEmpty); }
                var isIndex = frame.Function && tokens[frame.Opening].Text == "INDEX(";
                var indexArguments = isIndex ? frame.Mapped?.Arguments ?? frame.ComparisonSelectionArguments : null;
                var indexError = indexArguments is { Count: > 0 } ? FailedReferenceSourceError(indexArguments[0]) : null;
                if (!operand && isIndex && frame.Separators == 0 && indexError is null)
                {
                    // Excel needs a position argument. Zero on both axes preserves the source reference.
                    for (var axis = 0; axis < 2; axis++)
                    {
                        Add(",");
                        var start = tokens.Count;
                        Add("0", null, true);
                        frame.Mapped?.Arguments.Add((start, tokens.Count));
                    }
                }
                if (!frame.Function) { tokens[frame.Start - 1] = tokens[frame.Start - 1] with { GroupEnd = tokens.Count }; }
                frames.RemoveAt(frames.Count - 1);
                if (frame.Function) { functions--; }
                ComposedSwitch? mappedSwitch = null;
                if (pendingMappedSwitch.Owner is not null && ReferenceEquals(frame.Mapped, pendingMappedSwitch.Owner))
                {
                    mappedSwitch = pendingMappedSwitch.Sites.Candidate;
                    pendingMappedSwitch = default;
                }
                var containsAbsence = absentWorksheetReferences > frame.AbsentAtOpen;
                if (firstCountLogical is { } logical
                    && ReadWorksheetCountLogicalCondition(frame, logical, worksheetCountUnions) is { } statusCondition)
                { countLogicalCondition = statusCondition; }
                if (TryCompileWorksheetScalarFunction(frame, source.AsSpan(position + 1), worksheetCountPredicate,
                    worksheetCountUnions, firstCountLogical, countLogicalCondition) is { } scalarFunction)
                {
                    if (frame.Mapped is not null) { mappedFunctions--; }
                    ReplaceTail(frame.Opening, scalarFunction, numeric: tokens[frame.Opening].Text is "COUNT(" or "N(");
                    position++;
                    operand = false;
                    continue;
                }
                if (CompileTextJoinConditional(frame, source.AsSpan(position + 1), textJoinFirst, textJoinSecond) is { } textJoinIf)
                {
                    if (frame.Mapped is not null) { mappedFunctions--; }
                    ReplaceTail(frame.Opening, textJoinIf, numeric: false);
                    position++;
                    operand = false;
                    continue;
                }
                if (leftCountUnion is { } left
                    && CompileWorksheetCountUnionArithmetic(frame, left, source.AsSpan(position + 1)) is { } countArithmetic)
                {
                    ReplaceTail(0, countArithmetic, numeric: true);
                    position++;
                    operand = false;
                    continue;
                }
                if (ReadLeftWorksheetCountUnion(frame, source.AsSpan(position + 1)) is { } countUnion)
                { leftCountUnion = countUnion; }
                if (frame.Opening == 1 && TryReadWorksheetCountFallback(frame) is { } countFallback)
                { worksheetCountFallback = countFallback; }
                if (worksheetCountFallback is { } countInIfError
                    && CompileWorksheetCountFallback(frame, source.AsSpan(position + 1), countInIfError) is { } countIfError)
                {
                    if (frame.Mapped is not null) { mappedFunctions--; }
                    ReplaceTail(frame.Opening, countIfError, numeric: false);
                    position++;
                    operand = false;
                    continue;
                }
                if ((TryCompileSearchPredicate(frame, source.AsSpan(position + 1), deferredSearchPosition)
                    ?? TryCompileTextPositionFallback(frame, source.AsSpan(position + 1), deferredSearchPosition)) is { } textPositionConsumer)
                {
                    if (frame.Mapped is not null) { mappedFunctions--; }
                    ReplaceTail(frame.Opening, textPositionConsumer, numeric: false);
                    position++;
                    operand = false;
                    continue;
                }
                if (trackConditionalUnions && TryCompileConditionalReferenceSum(frame, out var conditionalSum))
                {
                    if (conditionalSum is null) { return Unsupported(MissingWorksheetOperator); }
                    if (frame.Mapped is not null) { mappedFunctions--; }
                    CheckNesting(conditionalSum, "SUM");
                    ReplaceTail(frame.Opening, conditionalSum, numeric: true);
                    tokens[^1] = tokens[^1] with { ContainsAbsentWorksheet = containsAbsence };
                    position++;
                    operand = false;
                    continue;
                }
                if (indexError is not null || containsAbsence && frame.Function && frame.Separators == 0
                    && tokens[frame.Opening].Text is "ROW(" or "COLUMN("
                    && IsAbsentWorksheetNameError((frame.Start, tokens.Count)))
                {
                    // Excel requires reference syntax in these positions even
                    // when the reference has already failed name resolution.
                    if (frame.Mapped is not null) { mappedFunctions--; }
                    var error = indexError is not null && indexArguments is not null
                        ? CompileFailedIndex(indexArguments, indexError) : "#NAME?";
                    if (error is null) { return null; }
                    ReplaceTail(frame.Opening, error, numeric: false);
                    tokens[^1] = tokens[^1] with { ContainsAbsentWorksheet = true };
                    position++;
                    operand = false;
                    continue;
                }
                var selection = isIndex || !hasComparisonSyntax ? null : ReadComparisonSelection(frame);
                var indexSelection = isIndex ? ReadComparisonIndex(frame) : null;
                var reuseIndexProjection = indexSelection is { HasNestedSelection: false };
                var qualifiesFailedChoice = QualifiesFailedReferenceChoice(frame);
                var absentResult = containsAbsence ? ReadAbsentWorksheetResult(frame) : null;
                var liveUnionChoice = trackConditionalUnions && !containsAbsence ? ReadLiveConditionalSumChoice(frame) : null;
                if (containsAbsence && frame.Function && tokens[frame.Opening].Text == "IFERROR("
                    && (frame.Mapped?.Arguments ?? frame.ComparisonSelectionArguments) is [var primary, var fallback]
                    && ReadAbsentWorksheetCell(primary) is { } missing)
                {
                    if (frame.Mapped is not null) { mappedFunctions--; }
                    var replacement = CatchValueError(missing, TokenText(fallback));
                    if (replacement is null) { return null; }
                    ReplaceTail(frame.Opening, replacement, numeric: false);
                    tokens[^1] = tokens[^1] with { AbsentWorksheetCell = absentResult, ContainsAbsentWorksheet = true };
                    position++;
                    operand = false;
                    continue;
                }
                var projectedMathBranches = frame.ClassifyingMathBranches is { } mathBranches
                    && ProjectClassifyingMathBranches(frame, mathBranches, source.AsSpan(position + 1).TrimStart());
                if (frame.Mapped is { } call)
                {
                    mappedFunctions--;
                    (string Text, bool Array)? conditionalTextJoin = null;
                    var expression = call.Name switch
                    {
                        _ when IsCriteriaFunction(call.Name) => CompileCriteria(call, frame.Opening == 0 && source.AsSpan(position + 1).TrimStart().IsEmpty),
                        _ when IsDatabaseFunction(call.Name) => CompileDatabaseFunction(call),
                        _ when IsBitwiseOperation(call.Name) => CompileBitwiseOperation(call),
                        _ when IsMappedTrigonometricFunction(call.Name) => CompileTrigonometric(call),
                        _ when IsElementaryMath(call.Name) => CompileElementaryMath(call, source.AsSpan(position + 1).TrimStart()),
                        _ when IsDistributionFunction(call.Name) => CompileDistribution(call),
                        _ when IsStudentTest(call.Name) => CompileStudentTest(call),
                        _ when IsVarianceTest(call.Name) => CompileVarianceTest(call),
                        _ when IsChiSquareTest(call.Name) => CompileChiSquareTest(call),
                        _ when IsZTest(call.Name) => CompileZTest(call),
                        "MOD" => CompileModulo(call),
                        "POWER" => CompilePower(call, ref mappedSwitch, ref powerText),
                        _ when IsFactorial(call.Name) => CompileFactorial(call),
                        _ when IsCombinatorialFunction(call.Name) => CompileCombinatorialFunction(call, source.AsSpan(position + 1)),
                        _ when IsStepComparison(call.Name) => CompileStepComparison(call),
                        _ when IsParityFunction(call.Name) => CompileParity(call),
                        _ when IsQuotientFunction(call.Name) => CompileQuotientFunction(call),
                        _ when IsDirectedRounding(call.Name) => CompileDirectedRounding(call),
                        _ when IsScalarFinance(call.Name) => CompileScalarFinance(call, source.AsSpan(position + 1)),
                        _ when call.OffsetSelector => CompileOffsetSelector(call),
                        "IFERROR" or "IFNA" when hasSavedReferenceError && call.Arguments.Count == 2
                            && IsSavedReferenceError(call.Arguments[0]) && InPositionReferenceArgument(frames.Count - 1)
                            => call.Name == "IFERROR" ? Argument(call.Arguments[1]) : InvalidReferenceArgument,
                        "INDEX" when call.FinanceIndex && !call.IndexHasArea => TokenText((call.Opening, tokens.Count)) + ")",
                        "INDEX" when call.FinanceIndex || InScalarIndexContext() || IsFinanceIndexSelection(call) => CompileScalarIndex(call),
                        "INDEX" when CanProjectOrdinaryIndex(call, position) => CompileWorksheetIndexProjection(call,
                            InnermostMappedCall(), preciseOrdinals: reuseIndexProjection && call.WorksheetIndex == WorksheetIndexUse.Scalar),
                        "INDEX" => CompileComposedNative(call, call.Name, TokenText((call.Opening, tokens.Count)) + ")"),
                        "OFFSET" => CompileOffset(call, source.AsSpan(position + 1).TrimStart()),
                        "INDIRECT" => CompileIndirect(call),
                        "MULTINOMIAL" => CompileMultinomial(call),
                        "GCD" or "LCM" => CompileIntegerReduction(call),
                        "IRR" => CompileIrr(call),
                        "MIRR" => CompileMirr(call),
                        "XIRR" => CompileXirr(call),
                        "NPV" => CompileNpv(call),
                        "XNPV" => CompileXnpv(call),
                        "FVSCHEDULE" => CompileFutureValueSchedule(call),
                        "SEARCH" => CompileSearch(call, source.AsSpan(position + 1).Trim(" \t\r\n").IsEmpty, out deferredSearchPosition),
                        "FIND" => CompileFind(call, source.AsSpan(position + 1).Trim(" \t\r\n").IsEmpty),
                        "TIME" => CompileTime(call),
                        "SUBTOTAL" => CompileSubtotal(call),
                        AuthoredAggregate => CompileAuthoredAggregate(call, source.AsSpan(position + 1).TrimStart(), aggregateQuantileBlankChoice),
                        "PROB" => CompileProbability(call, source.AsSpan(position + 1).TrimStart()),
                        "COM.MICROSOFT.MODE.MULT" => CompileModeVector(call, source.AsSpan(position + 1).TrimStart()),
                        "COM.MICROSOFT.MODE.SNGL" => CompileModeSingle(call, source.AsSpan(position + 1).TrimStart()),
                        _ when IsAggregate(call.Name) => CompileAggregate(call),
                        "SUM" when call.HasOrdinaryIndex => CompileWorksheetSum(call),
                        "SUM" when authoredArray && call.Arguments.Any(IsCompleteOffset) => CompileOffsetArraySum(call),
                        "SUM" when hasVectorLookupSyntax == true => CompileLookupSum(call),
                        "ABS" when call.HasOrdinaryIndex => CompileWorksheetAbs(call),
                        "DATE" => CompileDate(call),
                        "DAYS" => CompileDays(call),
                        "DAYS360" => CompileDays360(call),
                        "DATEDIF" => CompileDateDif(call),
                        "YEARFRAC" => CompileYearFrac(call),
                        _ when IsCalendarDifference(call.Name) => CompileCalendarDifference(call),
                        _ when IsCalendarSize(call.Name) => CompileCalendarSize(call),
                        _ when IsEasterSunday(call.Name) => CompileEasterSunday(call),
                        "NETWORKDAYS" or NetworkdaysIntl => CompileNetworkdays(call, source.AsSpan(position + 1).TrimStart().IsEmpty),
                        "WORKDAY" or WorkdayIntl => CompileWorkday(call, source.AsSpan(position + 1).TrimStart().IsEmpty),
                        "EDATE" or "EOMONTH" => CompileMonthOffset(call),
                        "IF" or "IFERROR" when ConditionalMirrHasArea(call) => UnsupportedReference("MIRR has no qualified mapping for conditional payment areas."),
                        "IF" => CompileComposedIf(call, ref mappedSwitch),
                        "IFERROR" => CompileComposedIfError(call),
                        "ISNUMBER" when InnermostMappedCall() is { Name: Unique, Arguments.Count: 0 } => CompileUniqueNumericPredicate(call),
                        "CHOOSE" when InReferenceQuery() => CompileSheetChoice(call),
                        "CHOOSE" when InFindOperand() || InTextPictureValueOperand() => CompileTrackedScalarChoice(call),
                        "CHOOSE" => TokenText((call.Opening, tokens.Count)) + ")",
                        TextJoin => CompileTextJoin(call, frame.Opening == 0 && source.AsSpan(position + 1).TrimStart().IsEmpty,
                            IsWorksheetTextJoinArm(call.Opening),
                            out conditionalTextJoin),
                        Concat => CompileConcat(call),
                        _ when ComposesNativeArguments(call.Name) || ComposesTextArguments(call.Name)
                            || IsNativeReductionFunction(call.Name) && hasDatabaseSyntax == true
                            || call.Name is "AND" or "OR" or "NOT"
                            => CompileComposedNative(call, call.Name, TokenText((call.Opening, tokens.Count)) + ")"),
                        "IFNA" when call.ClassifiesFailedOffset => CompileClassifyingOffsetIfNa(call, source.AsSpan(position + 1).TrimStart()),
                        "IFNA" when call.ClassifyingMathPrimary is { } mathPrimary && call.Arguments is [_, var mathFallback]
                            && IsCompleteErrorClassifierArgument(call.Opening, source.AsSpan(position + 1).TrimStart())
                            && IsQualifiedClassifierConstant(mathFallback) => CompileClassifyingMathIfNa(call, mathPrimary, mathFallback),
                        "IFNA" when InReferenceQueryBranch() => CompileSheetIfNa(call),
                        "IFNA" when ReferenceOrdinalContext() || InFindOperand() || InTextPictureValueOperand()
                            || hasComparisonSyntax && (hasComposedTextSyntax ??= HasComposedTextSyntax(source))
                            => CompileComposedIfError(call),
                        "IFNA" => CompileNativeScalar(call, 2, "_xlfn.IFNA"),
                        "MDETERM" or "MINVERSE" => CompileSquareMatrix(call),
                        "MMULT" => CompileMatrixProduct(call),
                        "MUNIT" => CompileMatrixUnit(call),
                        Sequence => CompileSequence(call),
                        "TRANSPOSE" => CompileTranspose(call, source.AsSpan(position + 1)),
                        "FREQUENCY" => CompileFrequency(call),
                        "TREND" or "GROWTH" or "LINEST" or "LOGEST" => CompileRegression(call, frame.Opening == 0 && source.AsSpan(position + 1).TrimStart().IsEmpty),
                        Filter => CompileFilter(call, source.AsSpan(position + 1)),
                        Take or Drop => CompileSlice(call, frame.Opening == 0 && source.AsSpan(position + 1).TrimStart().IsEmpty),
                        Expand => CompileExpand(call),
                        HStack or VStack => CompileStack(call),
                        ToCol or ToRow => CompileFlatten(call),
                        WrapCols or WrapRows => CompileWrap(call),
                        TextBefore or TextAfter => CompileTextDelimiter(call),
                        TextSplit => CompileTextSplit(call),
                        LibreOfficeRegex => CompileRegex(call, frame.Opening == 0 && source.AsSpan(position + 1).TrimStart().IsEmpty),
                        ChooseRows or ChooseColumns => CompileArraySelection(call),
                        Unique => CompileUnique(call),
                        Sort => CompileSort(call),
                        SortBy => CompileSortBy(call),
                        "UNICODE" => CompileUnicodeCodePoint(call),
                        "UNICHAR" => CompileUnicodeCharacter(call),
                        "CHAR" or "CODE" => CompileByteCharacter(call),
                        "ROMAN" => CompileRoman(call),
                        "ARABIC" => CompileArabic(call),
                        "DECIMAL" => CompileDecimal(call),
                        "BASE" => CompileBase(call),
                        "VALUE" => CompileValue(call),
                        _ when IsSignedRadixFunction(call.Name) => CompileSignedRadix(call),
                        "CLEAN" => CompileClean(call),
                        "DOLLAR" or "FIXED" => CompileDecimalFormat(call),
                        "TEXT" => CompileTextPicture(call),
                        "NUMBERVALUE" => CompileNumberValue(call, frame.Opening == 0 && source.AsSpan(position + 1).TrimStart().IsEmpty),
                        AuthoredLet => CompileAuthoredLet(call, source.AsSpan(position + 1)),
                        "N" when InAuthoredLet() => CompileAuthoredLetNumber(call),
                        "ERROR.TYPE" or "N" or "T" => CompileNativeScalar(call, 1, call.Name),
                        "SHEET" or "SHEETS" => CompileSheetFunction(call),
                        "CELL" => CompileCellReference(call),
                        "AREAS" => CompileAreaCount(call),
                        "TYPE" => CompileType(call),
                        "ROW" or "COLUMN" => CompileLookupPositionQuery(call),
                        "ISFORMULA" or "ISREF" => CompileReferencePredicate(call),
                        Ifs or Switch => CompileBranches(call, projectedMathBranches, source.AsSpan(position + 1), ref composedSwitch, ref pendingMappedSwitch),
                        XMatch or XLookup => CompileExtendedLookup(call, source.AsSpan(position + 1), lookupSearchChoice),
                        "LOOKUP" => CompileVectorLookup(call),
                        Concatenate => CompileConcatenate(call),
                        "TODAY" or "NOW" => CompileCurrentDateTime(call),
                        "DATEVALUE" => CompileDateValue(call),
                        "TIMEVALUE" => CompileTimeValue(call),
                        "HOUR" or "MINUTE" or "SECOND" => CompileClock(call),
                        "YEAR" or "MONTH" or "DAY" or "WEEKDAY" or "WEEKNUM" or "ISOWEEKNUM" => CompileCalendarPart(call),
                        _ => CompileLookup(call)
                    };
                    if (expression is null) { return null; }
                    if (call.Name is "IF" or "IFERROR" or "IFNA" or "CHOOSE" && InFormulaPresenceBranch())
                    { call.PresenceStatus = CompileConditionalPresence(call); }
                    var rendered = CombineArithmeticScopes(expression, call.GeneratedLet, call.PrefixLength, call.Name);
                    if (mappedSwitch is { } site && ReferenceEquals(rendered, site.Carrier))
                    {
                        if (composedMappedSwitch.Parent == call.Name) { composedMappedSwitch.Candidate = null; }
                        else if (composedMappedSwitch.Parent is null || call.Name == "IF") { composedMappedSwitch = (call.Name, site); }
                    }
                    // ReplaceMapped retains this string on the IF token. The
                    // outer quantile requires it as the whole selector.
                    if (call.Name == "IF" && InAggregateQuantileArgument()
                        && IsAggregateQuantileBlankChoice(call) && ReferenceEquals(rendered, expression))
                    { aggregateQuantileBlankChoice = rendered; }
                    if (call.Name == "IF" && ReadLookupSearchChoice(call, rendered) is { } searchChoice)
                    { lookupSearchChoice = searchChoice; }
                    if (call.Name == "N" && call.Arguments is [var numeric] && IsLiveAuthoredCell(numeric)
                        && frames.Count != 0 && frames[^1].Mapped is { } criteria
                        && (IsOrderedCriterionPosition(criteria) || IsFourthValueCriterionPosition(criteria)
                            && criteria.LocalizedTextNumericCriterion is { DecimalPoint: ArabicDecimalPoint, Grouping: SpaceGrouping }))
                    {
                        if (calcProducer && criteria.Name is "COUNTIFS" or "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs)
                        {
                            if (criteria.Arguments.Count is 5 or 6 or 8 || criteria is { Name: "COUNTIFS", Arguments.Count: 7 })
                            { criteria.FirstLiveNumericCriterion = criteria.EarlierLiveNumericCriterion; }
                            criteria.EarlierLiveNumericCriterion = criteria.LiveNumericCriterion;
                        }
                        criteria.LiveNumericCriterion = (call.Opening, tokens[Unwrap(numeric).Start].Text);
                    }
                    if (call.Name == "T" && call.Arguments is [var text] && IsLiveAuthoredCell(text)
                        && InnermostMappedCall() is { Name: "NUMBERVALUE", Arguments.Count: 0 } numberValue)
                    {
                        numberValue.NumberValueTextInput = (call.Opening, tokens[Unwrap(text).Start].Text);
                    }
                    if (countLogicalCondition is { } liveCondition && ReadWorksheetCountLogicalNumber(call, rendered) is { } liveNumber)
                    { countLogicalCondition = liveCondition with { LiveNumber = liveNumber }; }
                    var countPredicate = ReadWorksheetCountPredicate(call, rendered);
                    if (countPredicate is not null) { worksheetCountPredicate = countPredicate; }
                    if (worksheetCountUnions.Second is null
                        && ReadWorksheetCountUnionOperand(call, rendered, countPredicate) is { } countUnionOperand)
                    {
                        worksheetCountUnions = worksheetCountUnions.First is null
                            ? new(countUnionOperand, null) : worksheetCountUnions with { Second = countUnionOperand };
                    }
                    if (conditionalTextJoin is { } join)
                    {
                        var branch = new TextJoinBranch(rendered, join.Text, join.Array);
                        var firstArm = tokens[0].Text == "IF(" ? 1 : 0;
                        if (frames[1].Separators == firstArm) { textJoinFirst = branch; }
                        else { textJoinSecond = branch; }
                    }
                    ReplaceMapped(call, rendered);
                    if (liveUnionChoice is not null)
                    { tokens[^1] = tokens[^1] with { ConditionalSumChoice = liveUnionChoice with { End = tokens.Count } }; }
                    if (containsAbsence) { tokens[^1] = tokens[^1] with { ContainsAbsentWorksheet = true }; }
                    if (qualifiesFailedChoice) { tokens[^1] = tokens[^1] with { QualifiedFailedReferenceChoiceEnd = tokens.Count }; }
                    if (selection is not null)
                    { tokens[^1] = tokens[^1] with { ComparisonSelection = selection }; }
                    if (absentResult is not null)
                    { tokens[^1] = tokens[^1] with { AbsentWorksheetCell = absentResult }; }
                    if (indexSelection is not null)
                    {
                        if (reuseIndexProjection && call is
                            { GeneratedLet: { } program, ComparisonIndexReference: { } reference, FinanceSelectionFailure: { } failure })
                        { indexSelection = indexSelection with { Projection = new(program, reference, failure) }; }
                        tokens[^1] = tokens[^1] with { ComparisonIndex = indexSelection };
                    }
                    position++;
                    operand = false;
                    continue;
                }
                RememberScalarResult(frame);
                if (selection is not null)
                { tokens[frame.Opening] = tokens[frame.Opening] with { ComparisonSelection = selection }; }
                if (indexSelection is not null)
                { tokens[frame.Opening] = tokens[frame.Opening] with { ComparisonIndex = indexSelection }; }
                if (!operand && frame.Function && frame.Separators == 0 && tokens[frame.Opening].Text == "IF(")
                { Add(",TRUE(),FALSE()"); }
                Add(")");
                if (liveUnionChoice is not null)
                { tokens[frame.Opening] = tokens[frame.Opening] with { ConditionalSumChoice = liveUnionChoice }; }
                if (qualifiesFailedChoice)
                { tokens[frame.Opening] = tokens[frame.Opening] with { QualifiedFailedReferenceChoiceEnd = tokens.Count }; }
                if (absentResult is not null)
                {
                    tokens[frame.Opening] = tokens[frame.Opening] with
                    {
                        AbsentWorksheetCell = absentResult,
                        AbsentWorksheetSelectionEnd = tokens.Count
                    };
                }
                position++; operand = false; continue;
            }
            if (c == ';')
            {
                var frame = frames[^1];
                if (!frame.Function || operand && tokens.Count != frame.Start) { Invalid(); }
                if (!FinishReferenceTerm(ref frame, absentWorksheetReferences, source.AsSpan(position))) { return Unsupported(MissingWorksheetOperator); }
                ReducePower(frame, ref callSequence, ref powerText);
                ReduceScalarComparison(frame, wholeFormula: false, worksheetCount: null, default);
                if (frame.Separators == 0 && (IsWorksheetCountLogical(frame) || IsWorksheetCountLogicalCondition(frame, frames.Count - 1)))
                {
                    if (worksheetCountUnions.Second is not null)
                    { firstCountLogical = new(tokens.Count, worksheetCountUnions); }
                    worksheetCountUnions = default;
                }
                frame = CaptureFailedIndexArguments(frame);
                FinishArgument(frame, position > lastErrorInspector, hasSavedReferenceError);
                if (deferredPowerChoiceCharacters != 0 && frame.Opening == 0)
                { FinishPowerChoiceArm(frame, in powerText, frame.Separators < CalcChoiceArms); }
                frame = RememberScalarArgument(frame);
                if (frame.Separators >= 254) { Limit("A function exceeds the XLSX 255-argument bound."); }
                Add(","); position++;
                frames[^1] = frame with { Start = tokens.Count, Separators = frame.Separators + 1, UnionCount = 0,
                    TermStart = -1, ReferenceTermStart = -1, Power = -1, Comparison = -1 };
                operand = true; continue;
            }
            if (c == '(')
            {
                if (!operand) { Invalid(); }
                Add("("); position++;
                frames.Add(new(-1, tokens.Count, 0, 0, null) { AbsentAtOpen = absentWorksheetReferences });
                continue;
            }
            if (c == '%')
            {
                if (operand) { Invalid(); }
                var frame = frames[^1];
                if (!FinishReferenceTerm(ref frame, absentWorksheetReferences, default)) { return Unsupported(MissingWorksheetOperator); }
                frames[^1] = frame;
                Add("%"); position++; continue;
            }
            if (c is '+' or '-' or '*' or '/' or '^' or '&' or '=' or '<' or '>' or ':' or '!' or '~')
            {
                if (operand && c is not ('+' or '-')) { Invalid(); }
                if (c is not (':' or '!' or '~'))
                {
                    var frame = frames[^1];
                    if (!operand)
                    {
                        if (!FinishReferenceTerm(ref frame, absentWorksheetReferences, default)) { return Unsupported(MissingWorksheetOperator); }
                        ReducePower(frame, ref callSequence, ref powerText);
                    }
                    // A second caret closes the preceding power. The other binary
                    // arithmetic, concatenation and comparison operators start a new term.
                    if (!frame.HasReferenceTermOperator) { frame = frame with { ReferenceTermStart = tokens.Count + 1 }; }
                    frames[^1] = operand ? frame : c == '^' ? frame with { Power = tokens.Count }
                        : frame with { TermStart = tokens.Count + 1, Power = -1 };
                }
                var op = c.ToString(); position++;
                if (c is '<' or '>' && position < source.Length && (source[position] == '=' || c == '<' && source[position] == '>'))
                {
                    op += source[position++];
                }
                if (c is '=' or '<' or '>')
                {
                    var frame = frames[^1];
                    frames[^1] = frame with { Comparison = frame.Comparison == -1 ? tokens.Count : -2 };
                }
                if (c is '~' or ':' or '!' && InAuthoredLet()) { return Unsupported(AuthoredLetUnsupported); }
                var consumer = c is '~' or ':' or '!' ? InnermostMappedCall() : null;
                if (consumer is { Name: TextJoin })
                { return Unsupported("TEXTJOIN requires separate rectangular areas or scalar operands. Explicit reference operators have no qualified mapping."); }
                if (consumer is { Name: Concat })
                { return Unsupported("CONCAT requires separate rectangular areas or scalar operands. Explicit reference operators have no qualified mapping."); }
                if (consumer is { Name: "UNICODE" or "N" or "T" })
                { return Unsupported(consumer.Name + " requires a scalar argument. Explicit reference operators have no qualified mapping."); }
                if (c is '~' or ':' or '!') { TrackReferenceOperators(consumer, c == '~', 1); }
                if (consumer is not null && IsNumeralFunction(consumer.Name) && c is ':' or '!' && !ReducesArea())
                { return Unsupported(consumer.Name + " requires bracketed areas. Explicit range and intersection operators have no qualified mapping."); }
                if (consumer is not null && InFormulaPresenceBranch())
                { return Unsupported("ISFORMULA requires a single-cell reference. Explicit reference operators have no qualified mapping."); }
                if (consumer is { FinanceIndex: true, Arguments.Count: 0 })
                { return Unsupported("INDEX in a finance operand requires one explicit worksheet range."); }
                if (consumer is { Name: "SEARCH" } || c is '~' or ':' or '!' && InSearchArgument() && !ReducesArea())
                { return Unsupported("SEARCH requires scalar arguments. Explicit reference operators have no qualified mapping."); }
                if (c is '~' or ':' or '!' && InBitwiseArgument() && !ReducesArea())
                { return Unsupported("Bitwise functions require scalar arguments. Explicit reference operators have no qualified mapping."); }
                if (c is '~' or ':' or '!' && ScalarFunctionRequirement(allowCombinatorialArrays: c != '~') is { } scalar && !ReducesArea())
                { return Unsupported(scalar + " Explicit reference operators have no qualified mapping."); }
                if (c is '~' or ':' or '!' && InScalarBranchArgument() && !ReducesArea())
                { return Unsupported("IFS and SWITCH require scalar arguments. Explicit reference operators have no qualified mapping."); }
                if (c is '~' or ':' or '!' && InExtendedLookupScalarArgument() && !ReducesArea())
                { return Unsupported("Extended lookup keys and fallbacks require scalar values. Explicit reference operators have no qualified mapping."); }
                // These consumers read the list operator before emitting XLSX.
                if (c == '~' && consumer?.Name != "FREQUENCY" && !IsReferenceQuery(consumer?.Name))
                {
                    if (consumer is not null && HasMatrixOperands(consumer.Name))
                    { return Unsupported(consumer.Name + " requires a rectangular operand. Reference unions have no qualified mapping."); }
                    if (consumer is { Name: "TYPE" })
                    { return Unsupported("TYPE has no qualified mapping for reference unions."); }
                    if (consumer is not null && IsNumeralFunction(consumer.Name))
                    { return Unsupported(consumer.Name + " has no qualified mapping for reference unions."); }
                    if (consumer is { Name: "ERROR.TYPE" })
                    { return Unsupported("ERROR.TYPE requires a scalar argument; reference unions have no qualified mapping."); }
                    if (consumer is { Name: "MULTINOMIAL" or "IRR" or "MIRR" or "XIRR" or "NPV" or "XNPV" or "FVSCHEDULE" })
                    { return Unsupported(consumer.Name + " requires separate number sequences. Reference unions are omitted."); }
                    if (IsForecastPoint(consumer)) { return Unsupported("A forecast point requires a scalar value; reference unions are omitted."); }
                    if (consumer is { } businessDay && IsBusinessDayFunction(businessDay.Name))
                    { return Unsupported(businessDay.Name + " has no qualified mapping for reference unions; this formula is omitted."); }
                    if (consumer is not null && IsPairedStatistic(consumer.Name)) { return Unsupported("Paired statistics require rectangular operands; reference unions are omitted."); }
                    if (consumer is not null && IsSampleTest(consumer.Name))
                    {
                        var test = IsStudentTest(consumer.Name) ? "T-tests" : IsVarianceTest(consumer.Name) ? "F-tests" : "Chi-square tests";
                        return Unsupported(test + " require rectangular samples. Reference unions have no qualified mapping.");
                    }
                    if (consumer is { Arguments.Count: > 0 } && IsZTest(consumer.Name))
                    { return Unsupported("Z-test mean and deviation require scalar values. Reference unions have no qualified mapping."); }
                    if (IsLookupIndex(consumer)) { return Unsupported("Lookup result indexes require a scalar value; reference unions are omitted."); }
                    if ((validationScalar || InScalarStatisticArgument()) && !ReducesArea()) { return Unsupported("Scalar formula arguments require scalar values; explicit unions have no qualified mapping."); }
                    var frame = frames[^1];
                    frames[^1] = frame with { UnionCount = frame.UnionCount + 1 }; op = ",";
                }
                if (c is ':' or '!' && InScalarStatisticArgument() && !ReducesArea())
                { return Unsupported("Scalar statistic arguments have no qualified mapping for explicit reference operators."); }
                if (c is ':' or '!' or '~')
                {
                    var frame = frames[^1];
                    frames[^1] = frame with { HasReferenceTermOperator = true };
                    RecordMatrixSiblingArea(direct: false);
                }
                if (c == '!') { op = " "; }
                Add(op);
                if (c == '~') { tokens[^1] = tokens[^1] with { UnionOperator = true }; }
                if (c == '!' && IsReferenceQuery(consumer?.Name))
                { tokens[^1] = tokens[^1] with { ReferenceIntersectionOperator = true }; }
                operand = true; continue;
            }
            if (!operand) { Invalid(); }
            if (c == '{' && InnermostMappedCall() is { Arguments.Count: 2 or 3 } businessDays && IsBusinessDayFunction(businessDays.Name))
            {
                var weekend = businessDays.Arguments.Count == BusinessDayArgumentIndexes(businessDays.Name).Weekend;
                if (weekend && IsIntlBusinessDay(businessDays.Name))
                { return Unsupported(businessDays.Name + " requires a scalar weekend code or mask; this formula is omitted."); }
                var array = ReadConstantArray(source, ref position, businessDays.Name,
                    weekend ? ConstantArrayKind.Weekend : ConstantArrayKind.Holidays, out _);
                if (array is null) { return null; }
                Add(array);
                tokens[^1] = tokens[^1] with { WeekendMask = weekend, ConstantArray = !weekend };
                operand = false;
                continue;
            }
            if (c == '{')
            {
                var statistic = InnermostMappedCall();
                if (authoredArray || frames.Exists(static frame => frame.Mapped is { Name: TextBefore or TextAfter, Arguments.Count: 1 }
                        or { Name: TextSplit, Arguments.Count: 1 or 2 })
                    || statistic is not null
                    && (statistic.Name is "TYPE" or "AREAS" or "SUMPRODUCT" or "MODE" or "XOR" || HasMatrixOperands(statistic.Name) || IsNumeralFunction(statistic.Name) && InArrayCalculation()
                        || IsSampleTest(statistic.Name) && statistic.Arguments.Count < 2
                        || IsZTest(statistic.Name) && statistic.Arguments.Count == 0
                        || IsMean(statistic.Name) || IsPairedSquare(statistic.Name) || IncludesTextAndLogicals(statistic.Name) || IsStatisticDataArgument(statistic)
                        && (IsQuantile(statistic.Name) || IsRank(statistic.Name) || IsPercentRank(statistic.Name) || statistic.Name == "TRIMMEAN")
                        || statistic.Name is "MULTINOMIAL" or "GCD" or "LCM" || statistic is { Name: "NPV" or "XNPV", Arguments.Count: > 0 }
                        || statistic is { Name: "IRR" or "MIRR", Arguments.Count: 0 } or { Name: "XIRR", Arguments.Count: < 2 }
                        || statistic is { Name: "FVSCHEDULE", Arguments.Count: 1 }
                        || InCashFlowIndexSource(statistic)))
                {
                    var array = ReadConstantArray(source, ref position, statistic?.Name ?? "An authored array formula", ConstantArrayKind.Statistic,
                        out var scaledSubnormals);
                    if (array is null) { return null; }
                    Add(InTextDelimiter() ? EncodeDelimiterArray(array) : array);
                    tokens[^1] = tokens[^1] with { ConstantArray = true, ScaledSubnormalArray = scaledSubnormals };
                    operand = false; continue;
                }
            }
            if (c == '"')
            {
                var start = position++;
                var closed = false;
                while (position < source.Length)
                {
                    if (source[position++] != '"') { continue; }
                    if (position < source.Length && source[position] == '"') { position++; continue; }
                    closed = true; break;
                }
                if (!closed) { Invalid(); }
                if (position - start > 8192) { Limit("A formula string exceeds the XLSX formula-length bound."); }
                var literal = source[start..position];
                var opensBracket = literal.Contains('[');
                var closesBracket = literal.Contains(']');
                var colonComma = literal.Contains(":,", StringComparison.Ordinal);
                var braces = literal.Contains('{') || literal.Contains('}');
                var legacyRegex = (opensBracket || closesBracket || colonComma || braces) && InLegacyRegexChoiceOperand();
                var regex = (opensBracket || closesBracket || colonComma)
                    && (frames.Exists(static frame => frame.Mapped?.Name == LibreOfficeRegex) || legacyRegex || InTextPictureChoiceOperand());
                var find = (opensBracket || closesBracket) && InFindOperand();
                var escapeClosing = closesBracket && (regex || find || InTextSplit());
                if (escapeClosing || opensBracket && (regex || find || InTextDelimiter()) || regex && colonComma || legacyRegex && braces)
                {
                    var escaped = regex ? EscapeRegexWorkbookLiteral(literal) : EscapeFormulaBrackets(literal, escapeClosing);
                    if (legacyRegex && braces)
                    { escaped = escaped.Replace("{", "\"&CHAR(123)&\"", StringComparison.Ordinal).Replace("}", "\"&CHAR(125)&\"", StringComparison.Ordinal); }
                    Add("(" + escaped + ")");
                    tokens[^1] = tokens[^1] with { ReturnsText = true, ComputedExtent = (1, 1), AuthoredLiteral = literal };
                }
                else { Add(literal); }
                operand = false; continue;
            }
            if (char.IsAsciiDigit(c) || c == '.' && position + 1 < source.Length && char.IsAsciiDigit(source[position + 1]))
            {
                var start = position;
                while (position < source.Length && char.IsAsciiDigit(source[position])) { position++; }
                if (position < source.Length && source[position] == '.')
                {
                    position++;
                    var decimalStart = position;
                    while (position < source.Length && char.IsAsciiDigit(source[position])) { position++; }
                    if (position == decimalStart) { Invalid(); }
                }
                if (position < source.Length && source[position] is 'e' or 'E')
                {
                    position++;
                    if (position < source.Length && source[position] is '+' or '-') { position++; }
                    var exponentStart = position;
                    while (position < source.Length && char.IsAsciiDigit(source[position])) { position++; }
                    if (position == exponentStart) { Invalid(); }
                }
                if (position - start > 8192) { Limit("A numeric constant exceeds the XLSX formula-length bound."); }
                var number = source.AsSpan(start, position - start);
                if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                {
                    Limit("A formula constant exceeds finite XLSX numeric precision.");
                }
                if (RequiresExactNumber(number, value))
                {
                    Add(ExpandNumber(value), null, numeric: true);
                    tokens[^1] = tokens[^1] with { AuthoredNumber = value };
                }
                else { Add(number[0] == '.' ? string.Concat("0", number) : number.ToString(), null, numeric: true); }
                operand = false; continue;
            }
            if (c == '[')
            {
                var start = ++position;
                var quote = false;
                while (position < source.Length)
                {
                    if (source[position] == '\'')
                    {
                        if (quote && position + 1 < source.Length && source[position + 1] == '\'') { position += 2; continue; }
                        quote = !quote;
                    }
                    if (!quote && source[position] == ']') { break; }
                    position++;
                }
                if (position == source.Length || quote) { Invalid(); }
                if (position - start > 8192) { Limit("A reference exceeds the XLSX formula-length bound."); }
                var worksheetCount = RetainWorksheetCountReference(trackConditionalUnions, leftCountUnion?.End);
                var reference = Reference(source[start..position++], hasSavedReferenceError || worksheetCount,
                    out var area, out var explicitRange, out var scalarCell, out var absentWorksheet);
                if (reference is null) { return null; }
                if (absentWorksheet)
                {
                    absentWorksheetReferences++;
                }
                if (explicitRange && !scalarCell) { RecordMatrixSiblingArea(direct: true); }
                Add(reference, area, numeric: false);
                tokens[^1] = tokens[^1] with { AuthoredReference = true };
                if (absentWorksheet)
                {
                    tokens[^1] = tokens[^1] with
                    {
                        AbsentWorksheetError = true,
                        ContainsAbsentWorksheet = true,
                        AbsentWorksheetCell = reference == ReferenceErrorFormula ? MissingCell : null
                    };
                }
                if (scalarCell) { tokens[^1] = tokens[^1] with { ScalarCell = true }; }
                var referenceConsumer = InnermostMappedCall()?.Name;
                if (explicitRange && (referenceConsumer is AuthoredAggregate or "COM.MICROSOFT.MODE.SNGL" or "COM.MICROSOFT.MODE.MULT"
                        or "COUNTIFS" or "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs
                        or "MULTINOMIAL" or "GCD" or "LCM" or "IRR" or "MIRR" or "FVSCHEDULE"
                        or ToCol or ToRow or WrapCols or WrapRows or TextBefore or TextAfter or TextSplit
                    || scalarCell && PartialCellMatching && authoredMatrix is { Rows: 1, Columns: 1 }
                        && frames.Count > 0 && frames[^1] is { Function: true } projection
                        && tokens[projection.Opening].Text is ("IF(" or "ISTEXT(")
                        && frames.Exists(static frame => frame.Mapped is { } parent
                            && (IsMultipleCriteria(parent.Name) || parent.Name == "COUNTIF"))
                    || referenceConsumer is not null && (IsVarianceTest(referenceConsumer) || IsChiSquareTest(referenceConsumer) || IsZTest(referenceConsumer))))
                { tokens[^1] = tokens[^1] with { ExplicitRange = true }; }
                operand = false; continue;
            }
            if (c == '#')
            {
                var error = Errors.FirstOrDefault(e => source.AsSpan(position).StartsWith(e, StringComparison.Ordinal));
                if (error is null) { return Unsupported("This formula error constant has no XLSX mapping."); }
                Add(error); position += error.Length; operand = false; continue;
            }
            string? sheet = null;
            if (c == '\'')
            {
                sheet = Quoted(source, ref position);
                if (position >= source.Length || source[position] != '.') { return Unsupported("Quoted labels and external named expressions are not implemented."); }
                position++;
            }
            var explicitName = position + 1 < source.Length && source[position] == '$' && source[position + 1] == '$';
            if (explicitName) { position += 2; }
            string identifier;
            if (explicitName && position < source.Length && source[position] == '\'') { identifier = Quoted(source, ref position); }
            else
            {
                var start = position;
                while (position < source.Length && IdentifierCharacter(source[position])) { position++; }
                if (position == start) { return Unsupported("This formula syntax, array or label has no implemented translation."); }
                if (position - start > 255) { return Unsupported("A formula identifier exceeds the supported XLSX name length."); }
                identifier = source[start..position];
            }
            if (!explicitName && sheet is null && position < source.Length && source[position] == '(')
            {
                var function = identifier.ToUpperInvariant();
                if (function == AuthoredLet && (tokens.Count != 0 || frames.Count != 1
                        || namedDefinition || validationScalar || validationRange || InArrayCalculation())
                    || function != "N" && InAuthoredLet())
                { return Unsupported(AuthoredLetUnsupported); }
                if (function != "POWER") { RequireOriginalPowerChoiceLength(); }
                usesUnicodeTextPositions |= function is "LEN" or "LEFT" or "RIGHT" or "MID" or "REPLACE" or "FIND" or "SEARCH";
                var aggregate = IsAggregate(function);
                var dateTime = IsDateTimeFunction(function);
                var subtotal = function == "SUBTOTAL";
                var typeOperand = frames.Exists(static frame => frame.Mapped?.Name == "TYPE");
                var offsetSelector = IsReferenceSelector(function) ? ReferenceOperand() != ReferenceOperandRole.None
                    : function is "IFERROR" or "IFNA" && ReferenceOperand() == ReferenceOperandRole.Cell;
                var ordinaryIndex = function == "INDEX" ? ReadWorksheetIndexUse() : WorksheetIndexUse.Native;
                var mappedIndex = function == "INDEX" && (ordinaryIndex != WorksheetIndexUse.Native || InScalarIndexContext()
                    || typeOperand || InnermostMappedCall() is { Name: "NPV", Arguments.Count: > 0 }
                    || IsCashFlowProjection(InnermostMappedCall()) || InArrayCalculation()
                    && (HasPowerSyntax() || (hasPermutationSyntax ??= source.Contains("PERMUT", StringComparison.OrdinalIgnoreCase))));
                var financeIndex = function == "INDEX" && InnermostMappedCall() is { } parent && IsScalarFinance(parent.Name)
                    && (!mappedIndex || IsArrayDepreciation(parent.Name) && InAuthoredArrayCalculation());
                var mappedNative = function is AuthoredLet or "MOD" or "POWER" or "IFNA" or "UNICODE" or "ERROR.TYPE" or "TYPE" or "N" or "T" or "ISFORMULA" or "ISREF" or "OFFSET" or "CELL"
                    or TextJoin or Concat or Concatenate or Ifs or Switch or XMatch or XLookup or "MULTINOMIAL" or "GCD" or "LCM"
                    or "IRR" or "MIRR" or "XIRR" or "NPV" or "XNPV" or "FVSCHEDULE" or "MUNIT" or Sequence or LibreOfficeRegex or "FIND" or "TREND" or "GROWTH" or "LINEST" or "LOGEST" or AuthoredAggregate or "PROB" or "COM.MICROSOFT.MODE.MULT" or "COM.MICROSOFT.MODE.SNGL"
                    || HasMatrixOperands(function) || mappedIndex || financeIndex || IsBitwiseOperation(function) || IsMappedScalarFunction(function) || IsElementaryMath(function)
                    || IsDistributionFunction(function) || IsSampleTest(function) || IsZTest(function)
                    || IsNumeralFunction(function) || IsReferenceQuery(function)
                    || function == "INDIRECT" && StringReferences != StringReferenceSyntax.Unspecified
                        && !namedDefinition && !validationScalar && !validationRange && !InArrayCalculation()
                    || function == "SUM" && authoredArray && (hasOffsetSyntax ??= HasFunctionSyntax(source, "OFFSET("));
                var matching = IsCriteriaFunction(function) || IsDatabaseFunction(function) || function is "MATCH" or "VLOOKUP" or "HLOOKUP" or "LOOKUP" or "SEARCH";
                if (!FunctionNames.Contains(function) && !aggregate && !dateTime && !subtotal && !mappedNative && !matching)
                { return Unsupported("Unsupported formula function: " + identifier[..Math.Min(64, identifier.Length)] + "."); }
                if (++functions > 64) { Limit("A formula exceeds the XLSX 64-function nesting bound."); }
                var composedBranch = (function is "IF" or "IFERROR" || ComposesNativeArguments(function))
                    && (InLetComposition() || HasPowerSyntax() || HasNumeralSyntax() || (hasTextNumberSyntax ??= source.Contains("NUMBERVALUE", StringComparison.OrdinalIgnoreCase)
                            || source.Contains("DATEVALUE", StringComparison.OrdinalIgnoreCase) || source.Contains("TIMEVALUE", StringComparison.OrdinalIgnoreCase)
                            || HasFunctionSyntax(source, "DOLLAR(") || HasFunctionSyntax(source, "FIXED(") || HasFunctionSyntax(source, "TEXT("))
                        || (hasErrorOrFisherSyntax ??= HasFunctionSyntax(source, "ERF(") || HasFunctionSyntax(source, "ERFC(")
                            || HasFunctionSyntax(source, "COM.MICROSOFT.ERF.PRECISE(") || HasFunctionSyntax(source, "COM.MICROSOFT.ERFC.PRECISE(")
                            || HasFunctionSyntax(source, "FISHER(") || HasFunctionSyntax(source, "FISHERINV("))
                        || (function is "IFERROR" or "ISERROR")
                        && frames.Exists(static frame => frame.Mapped is { } parent && IsPairedData(parent)));
                composedBranch |= function is "SUM" or "ABS" && CanProjectWorksheetIndex()
                    && (hasIndexSyntax ??= source.Contains("INDEX(", StringComparison.OrdinalIgnoreCase));
                composedBranch |= function is "IF" or "IFERROR" or "CHOOSE" && InFormulaPresenceBranch();
                composedBranch |= validationBareSelector && function is "IF" or "CHOOSE";
                composedBranch |= authoredArray && function is "IF" or "IFERROR" or "CHOOSE"
                    && (hasLookupSyntax ??= HasFunctionSyntax(source, XLookup + "("));
                composedBranch |= function is "ROW" or "COLUMN"
                    && (hasLookupSyntax ??= HasFunctionSyntax(source, XLookup + "("));
                composedBranch |= function == "IFERROR" && hasSavedReferenceError
                    && InPositionReferenceArgument(frames.Count - 1);
                composedBranch |= function == "CHOOSE" && (ReferenceSelectionConsumer() is not null || InReferenceQuery());
                composedBranch |= function == "CHOOSE" && (InRegexChoiceOperand() || InTextPictureChoiceOperand());
                composedBranch |= function is "IF" or "IFERROR" or "IFNA"
                    && (InTextPictureChoiceOperand() || InTextPictureValueOperand());
                composedBranch |= function is "IF" or "IFERROR" or "IFNA"
                    && (ExtendedLookupCall() is { Arguments.Count: 0 } || InLegacyRegexChoiceOperand());
                composedBranch |= function is "IF" or "IFERROR" or "CHOOSE"
                    && (hasLegacyValueLookupSyntax ??= HasFunctionSyntax(source, "VLOOKUP(") || HasFunctionSyntax(source, "HLOOKUP(")
                        || HasFunctionSyntax(source, "LOOKUP("));
                composedBranch |= function == "SUM" && (hasVectorLookupSyntax ??= HasFunctionSyntax(source, "LOOKUP("));
                composedBranch |= function == "IF" && (HasTypedDatabaseSyntax() || InAggregateQuantileArgument());
                composedBranch |= function == "IF" && InLookupSearchChoice();
                composedBranch |= IsNativeReductionFunction(function) && (hasDatabaseSyntax ??=
                    MatchingSyntax == FormulaMatchSyntax.Literal && HasFunctionSyntax(source, "DSUM(")
                    || HasFunctionSyntax(source, "DCOUNT(") || HasFunctionSyntax(source, "DCOUNTA(")
                    || HasTypedDatabaseSyntax());
                composedBranch |= function == "CHOOSE" && (InFindOperand() || InTextPictureValueOperand());
                composedBranch |= ComposesTextArguments(function) && (HasNumeralSyntax() || hasComparisonSyntax);
                composedBranch |= hasComparisonSyntax && IsNativeReductionFunction(function);
                composedBranch |= hasComparisonSyntax && function is ("IF" or "IFERROR" or "AND" or "OR" or "ROUND" or "ROUNDUP" or "ROUNDDOWN" or "TRUNC" or "ATAN2")
                    && (hasComposedTextSyntax ??= HasComposedTextSyntax(source));
                composedBranch |= hasComparisonSyntax && function is ("IF" or "IFERROR")
                    && (hasSampleTestSyntax ??= HasFunctionSyntax(source, "TTEST(") || HasFunctionSyntax(source, "COM.MICROSOFT.T.TEST(")
                        || HasFunctionSyntax(source, "FTEST(") || HasFunctionSyntax(source, "COM.MICROSOFT.F.TEST(")
                        || HasFunctionSyntax(source, "LEGACY.CHITEST(") || HasFunctionSyntax(source, "COM.MICROSOFT.CHISQ.TEST(")
                        || HasFunctionSyntax(source, "ZTEST(") || HasFunctionSyntax(source, "COM.MICROSOFT.Z.TEST("));
                composedBranch |= typeOperand && (function is "AND" or "OR" or "NOT" || ComposesTextArguments(function));
                composedBranch |= function is "AND" or "OR" or "NOT" && ReferenceOrdinalContext();
                var call = matching || aggregate || dateTime || composedBranch || subtotal || mappedNative || offsetSelector
                    ? new MappedCall(function, tokens.Count, callSequence, characters)
                    {
                        FinanceIndex = financeIndex, WorksheetIndex = ordinaryIndex, OffsetSelector = offsetSelector,
                        LaterLogicalErrorInspector = namedReferenceSelector && function is "AND" or "OR" && position < lastErrorInspector
                    } : null;
                if (matching && (!MatchingEnabled || PartialCellMatching && !IsMultipleCriteria(function)
                    && !(function == "COUNTIF" && IsTypedPartialTextWorksheetFormula())))
                { return Unsupported("Matching formulas require supported calculation settings; the formula is omitted."); }
                if (call is not null)
                {
                    // Finance INDEX uses a separate counter for generated projection bindings.
                    if (!financeIndex) { callSequence++; }
                    mappedFunctions++;
                }
                Add(function + "(");
                if (function is "INDEX" or "OFFSET" or "IF" or "IFERROR" or "IFNA" or "CHOOSE" or XLookup)
                { tokens[^1] = tokens[^1] with { MayReturnReference = true }; }
                position++;
                var captureSelection = hasComparisonSyntax && ((function is "IF" or "CHOOSE" or "IFERROR" or "IFNA") && !InArrayCalculation()
                    || function == "INDEX" && CanProjectWorksheetIndex());
                var captureWorksheetNumberCondition = calcProducer && function == "IF" && tokens.Count == 1 && call is null
                    && source.AsSpan(position).TrimStart().StartsWith("ISNUMBER(", StringComparison.OrdinalIgnoreCase);
                var captureWorksheetCount = function == "COUNT" && call is null && IsCalcWorksheetFormula()
                    && (tokens.Count == 1 || tokens.Count == 2 && InWorksheetCountFallbackPrimary())
                    && source.AsSpan(position).Contains(';');
                var failedGeometryChoice = FailedReferenceChoice(function);
                var captureConditionalUnion = trackConditionalUnions && (function == "SUM" || function == "IF"
                    && frames.FindLast(static frame => frame.Function) is { Function: true } unionParent
                    && tokens[unionParent.Opening].Text == "SUM(");
                frames.Add(new(tokens.Count - 1, tokens.Count, 0, 0, call)
                {
                    AbsentAtOpen = absentWorksheetReferences,
                    FailedGeometryChoice = failedGeometryChoice,
                    ComparisonSelectionArguments = captureSelection || captureConditionalUnion || captureWorksheetNumberCondition || captureWorksheetCount
                        || failedGeometryChoice.Slot != 0
                        || trackAbsentWorksheetChoices && function is "IF" or "CHOOSE" or "IFERROR" or "IFNA"
                        ? call?.Arguments ?? [] : null
                });
                operand = true;
                continue;
            }
            if (sheet is null && !explicitName && IsAuthoredLetParameter(identifier) && InAuthoredLet())
            {
                Add(identifier);
                operand = false;
                continue;
            }
            var enclosing = InnermostMappedCall();
            var legacyLookupRange = enclosing is { Name: "LOOKUP", Arguments.Count: 1 or 2 }
                or { Name: "MATCH" or "VLOOKUP" or "HLOOKUP", Arguments.Count: 1 };
            var scopedRangeName = enclosing is not null && (IsDatabaseFunction(enclosing.Name)
                || enclosing.OffsetSelector && ReferenceOperand() is ReferenceOperandRole.Database or ReferenceOperandRole.Cell);
            var lookup = legacyLookupRange ? null : ExtendedLookupCall();
            var lookupValue = lookup is { Arguments.Count: 0 } or { Name: XLookup, Arguments.Count: 3 };
            if (sheet is null && !explicitName && identifier.LastIndexOf('.') is var qualifier && qualifier > 0
                && (scopedRangeName || legacyLookupRange || lookup is not null && (lookupValue || IsExtendedLookupVector(lookup))))
            {
                // Calc saves cross-sheet named operands as Sheet.Name when the sheet needs no quotes.
                var sheetName = identifier[..qualifier];
                if (ValidSheet(sheetName))
                {
                    sheet = sheetName;
                    identifier = identifier[(qualifier + 1)..];
                }
            }
            if (!IsName(identifier) && !lookupNames.HasCalcName(identifier, sheet is { Length: > 0 } ? sheet
                : context.Sheet ?? (baseAddress is null ? null : ReadNameAliasBasis(baseAddress))))
            { return Unsupported("This formula name cannot retain its identity in the supported XLSX name profile."); }
            if (ReferenceQueryConsumer(throughIndex: true)?.Name == "AREAS")
            { return Unsupported("Defined names in an AREAS reference operand can return unqualified reference lists; this formula is omitted."); }
            RecordMatrixSiblingArea(direct: true);
            var nativeName = (sheet is { Length: > 0 } ? QuoteSheet(sheet) + "!" : "") + identifier;
            if (lookup is not null && !IsExtendedLookupVector(lookup) && !ReducesArea()
                && (!lookupValue || lookupNames.Resolve(nativeName, context.Sheet) is not (1, 1)))
            { return Unsupported("Extended lookup keys and fallbacks require named operands bound to one fixed cell in their visible scope."); }
            if (validationName is not null && (sheet is null || validationOffsetList))
            {
                if (sheet is { Length: > 0 }) { sheets.Reference(sheet); }
                var resolved = validationName(sheet is { Length: > 0 } ? sheet : null, identifier);
                if (resolved is null) { return null; }
                Add(resolved);
                tokens[^1] = tokens[^1] with { MayReturnReference = true, DefinedName = true };
                operand = false;
                continue;
            }
            if (sheet is { Length: > 0 }) { sheets.Reference(sheet); }
            // An unqualified name inside a defined formula can bind at use time.
            // Retain a possible workbook reference even if later lowering drops the operand.
            var directListConsumer = sheet is null && !explicitName && DirectHorizontalListConsumer(source.AsSpan(position));
            lookupNames.ObserveOrdinaryName(identifier, sheet is { Length: > 0 } ? sheet : namedDefinition ? null : context.Sheet,
                directListConsumer, rebaseLocalAlias: sheet is null && IsCalcWorksheetFormula());
            if (namedDefinition && !validationRange)
            { namedAlias = (tokens.Count, new(identifier, sheet is { Length: > 0 } ? sheet : null)); }
            Add(namedReferenceSelector && sheet is not { Length: > 0 } && ReferenceOperand() == ReferenceOperandRole.None
                ? DeferDefinedOffsetAnchor(nativeName) : nativeName);
            tokens[^1] = tokens[^1] with { MayReturnReference = true, DefinedName = true };
            if (InnermostMappedCall() is { } current && (current is { Name: "NPV", Arguments.Count: > 0 } or { Name: "IRR" or "MIRR", Arguments.Count: 0 }
                || current is { Name: "FVSCHEDULE", Arguments.Count: 1 } || InCashFlowIndexSource(current)))
            { tokens[^1] = tokens[^1] with { PeriodicCashFlow = CashFlowKind.Named }; }
            operand = false;
        }
        if (operand || frames.Count != 1) { Invalid(); }
        var outer = frames[0];
        if (!FinishReferenceTerm(ref outer, absentWorksheetReferences, default)) { return Unsupported(MissingWorksheetOperator); }
        frames[0] = outer;
        if (arrayRequiringMatrixFunction is { } matrixFunction && hasUnreducedArea)
        {
            var subject = matrixFunction switch
            {
                "MMULT" or "TRANSPOSE" or "FREQUENCY" => matrixFunction,
                Filter => "FILTER",
                Take => "TAKE",
                Drop => "DROP",
                Expand => "EXPAND",
                HStack => "HSTACK",
                VStack => "VSTACK",
                ToCol => "TOCOL",
                ToRow => "TOROW",
                WrapCols => "WRAPCOLS",
                WrapRows => "WRAPROWS",
                TextBefore => "TEXTBEFORE",
                TextAfter => "TEXTAFTER",
                TextSplit => "TEXTSPLIT",
                ChooseRows => "CHOOSEROWS",
                ChooseColumns => "CHOOSECOLS",
                Unique => "UNIQUE",
                Sort => "SORT",
                SortBy => "SORTBY",
                Sequence => "SEQUENCE",
                _ => "A computed " + matrixFunction + " operand"
            };
            return Unsupported(subject + " requires array evaluation, which would change a neighboring range or name's scalar intersection.");
        }
        if (transposesPossibleBlanks)
        { context.Unsupported("TRANSPOSE can return blank cells from this operand. The live target formula represents these as empty text."); }
        if (filtersPossibleBlanks)
        { context.Unsupported("FILTER can return blank cells from its data or fallback. The live target formula represents these as empty text."); }
        if (hasSavedReferenceError) { RewriteSavedReferenceArgument(frames[0]); }
        ReducePower(frames[0], ref callSequence, ref powerText);
        ReduceScalarComparison(frames[0], wholeFormula: true, worksheetCountPredicate, worksheetCountUnions);
        // Keep existing direct selection ahead of mapped IF, then mapped POWER.
        var switchSite = composedSwitch.Seen ? composedSwitch.Candidate : composedMappedSwitch.Candidate;
        if (unqualifiedCaseComparison)
        { context.Unsupported("This comparison has no qualified case-sensitive mapping; the translated formula uses native text ordering or equality."); }
        if (deferredIndexCharacters > 0 && (characters > MaxFormulaLength || tokens.Exists(static token => token is { IndexComparison: not null, Text.Length: 0 }))
            && ComposeIndexComparisons(out var indexArray) is { } indexFormula)
        { return Complete(new(indexFormula, recalculate, WritesArrayFormula || indexArray) { WorksheetFeatures = worksheetFeatures }, null, -1, -1); }
        if (ShareScalarComparisons(out var packedComparisons) is { } sharedFormula)
        { return Complete(new(sharedFormula, recalculate, WritesArrayFormula || packedComparisons) { WorksheetFeatures = worksheetFeatures }, null, -1, -1); }
        if (expandedPowerChoiceOverlength && !WritesArrayFormula
            && RenderPowerTextChoice(in powerText) is { } choice)
        {
            expandedPowerChoiceOverlength = false;
            return Complete(new(choice, recalculate, false) { WorksheetFeatures = worksheetFeatures }, null, -1, -1);
        }
        RequireOriginalPowerChoiceLength();
        if (characters > MaxFormulaLength && deferredDateValueCharacters == 0)
        { Limit("A formula exceeds the XLSX 8192-character bound."); }
        if (usesGeneratedText) { ComposeTextConcatenation(0); }
        var output = new StringBuilder(characters);
        var switchOffset = -1;
        var powerOffset = -1;
        var singlePower = powerText.Single;
        foreach (var token in tokens)
        {
            if (switchSite is { } site && ReferenceEquals(token.Text, site.Carrier))
            { switchOffset = switchOffset == -1 ? output.Length + (token.Before ? 1 : 0) + site.Offset : -2; }
            if (singlePower is { } power && ReferenceEquals(token.Text, power.Carrier))
            { powerOffset = powerOffset == -1 ? output.Length + (token.Before ? 1 : 0) : -2; }
            AppendToken(output, token);
        }
        var assembled = output.ToString();
        var formula = assembled;
        // Calc can misparse a validation name that performs arithmetic outside the DATEVALUE scope.
        if ((ordinaryIndexArithmetic || HasSeparateArithmeticScopes(formula) || validationDateExpression && deferredDateValueCharacters != 0)
            && GeneratedLetArithmetic((0, tokens.Count)) is { } generated)
        {
            var program = generated.Program;
            if (ordinaryIndexArithmetic && program.ArrayEagerError is { } error)
            {
                var eager = NextVariableBalanceBinding();
                program = new([.. program.Declarations, new(eager, error)], $"IF(ISERROR({eager}),{eager},{program.Result})");
                var expression = RenderCombinedScope(program, 0, "INDEX arithmetic");
                if (expression is null) { Limit("INDEX arithmetic exceeds the XLSX formula bounds."); }
                else { formula = expression; }
            }
            else { formula = RenderCombinedScope(program, 0, "arithmetic expression") ?? formula; }
        }
        if (expandedNumbers) { CheckNesting(formula, "numeric constant"); }
        if (absentWorksheetReferences != 0) { CheckNesting(formula, "unresolved worksheet reference"); }
        if (formula.Length > MaxFormulaLength) { Limit("A formula exceeds the XLSX 8192-character bound."); }
        return Complete(new(formula, recalculate, WritesArrayFormula)
        {
            UsesNumberCodePoints = usesNumberCodePoints,
            WorksheetFeatures = worksheetFeatures
        }, assembled, switchOffset, powerOffset);

        CellFormula? Complete(CellFormula converted, string? assembled, int switchOffset, int powerOffset)
        {
            if (authoredArray) { converted = converted with { Expression = PreserveReferenceArrayResult(converted.Expression) }; }
            if (LegacyLookupDisplay((0, tokens.Count)) is { } lookup)
            {
                if (lookup.Length > MaxFormulaLength) { Limit("A lookup result exceeds the XLSX 8192-character bound."); }
                CheckNesting(lookup, "lookup result");
                converted = converted with { Expression = lookup };
            }
            if (usesOffsetArgumentScope && HasMultipleOffsetScopes(converted.Expression))
            { return Unsupported("OFFSET with multiple generated formula scopes has no qualified XLSX mapping."); }
            if (exactZTests.Count != 0)
            {
                var expression = ApplyExactZTests(converted.Expression);
                if (expression.Length > MaxFormulaLength) { Limit("A formula exceeds the XLSX 8192-character bound."); }
                CheckNesting(expression, "Z-test", 0);
                converted = converted with { Expression = expression };
            }
            if (hasSavedReferenceError)
            {
                var expression = RenderFormulaReferenceErrors(converted.Expression);
                if (expression.Length > MaxFormulaLength) { Limit("A formula exceeds the XLSX 8192-character bound."); }
                CheckNesting(expression, "reference error", 0);
                converted = converted with { Expression = expression };
            }
            // The token offsets are valid only if assembly survived every final rewrite.
            if (!converted.Array && ReferenceEquals(converted.Expression, assembled))
            {
                var switchGrowth = 0;
                if (switchOffset >= 0 && switchSite is { } site)
                {
                    var replacement = RenderTypedSwitch(site.Arguments);
                    var translated = converted.Expression.AsSpan();
                    if (translated.Length - site.Length + replacement.Length <= MaxFormulaLength)
                    {
                        var candidate = string.Concat(translated[..switchOffset], replacement,
                            translated[(switchOffset + site.Length)..]);
                        if (FitsNesting(candidate, 0))
                        {
                            converted = converted with { Expression = candidate };
                            switchGrowth = replacement.Length - site.Length;
                        }
                    }
                }
                if (powerOffset >= 0 && powerText.Single is { } power
                    && RenderPowerTextSite(converted.Expression, power, powerOffset, switchOffset, switchGrowth) is { } projected)
                { converted = converted with { Expression = projected }; }
                else if (switchSite is null && powerText.Multiple
                    && (RenderPowerTextChoice(in powerText) ?? RenderPowerTextConcatenation(in powerText)) is { } merged)
                { converted = converted with { Expression = merged }; }
            }
            if (calcProducer && !definition && !converted.Array && ReferenceEquals(converted.Expression, assembled)
                && tokens.Count == 3 && tokens[1].Text is ("+" or "-" or "*" or "/"))
            {
                var left = IsLocalScalarReference(tokens[0]);
                var right = IsLocalScalarReference(tokens[2]);
                if (left && (right || tokens[2].NumericLiteral) || right && tokens[0].NumericLiteral)
                { converted = converted with { LocalReferenceArithmetic = true }; }
            }
            deferredPowerChoiceCharacters = 0;
            NeedsUnicodeTextPositions |= usesUnicodeTextPositions;
            return converted;

            static bool IsLocalScalarReference(Token token) =>
                token is { ScalarCell: true, AuthoredReference: true, ExplicitRange: false, ContainsAbsentWorksheet: false }
                && !token.Text.Contains('!');
        }

        bool HasPowerSyntax() => hasPowerSyntax ??= ContainsUnquotedPowerSyntax(source);

        bool HasTypedDatabaseSyntax() => hasTypedDatabaseSyntax ??= HasFunctionSyntax(source, "DAVERAGE(")
            || HasFunctionSyntax(source, "DMAX(") || HasFunctionSyntax(source, "DMIN(") || HasFunctionSyntax(source, "DPRODUCT(")
            || HasFunctionSyntax(source, "DGET(") || HasFunctionSyntax(source, "DVAR(") || HasFunctionSyntax(source, "DVARP(")
            || HasFunctionSyntax(source, "DSTDEV(") || HasFunctionSyntax(source, "DSTDEVP(");
        void RecordMatrixSiblingArea(bool direct)
        {
            if (!composeMatrix || hasUnreducedArea || InAuthoredArrayCalculation()) { return; }
            // A direct reducer argument can consume a reference without changing
            // an implicit intersection in arithmetic wrapped around that reference.
            if (direct && frames[^1].Start == tokens.Count)
            {
                var remaining = source.AsSpan(position).TrimStart();
                var frame = frames.Count - 1;
                while (frame > 0 && !frames[frame].Function && frames[frame].Start == frames[frame - 1].Start + 1
                    && !remaining.IsEmpty && remaining[0] == ')')
                {
                    frame--;
                    remaining = remaining[1..].TrimStart();
                }
                if (frames[frame].Function && !remaining.IsEmpty && remaining[0] is ')' or ';'
                    && (ReducesArea() || InSequenceIndexSource(frame))) { return; }
            }
            hasUnreducedArea = true;
        }

        bool InSequenceIndexSource(int frame)
        {
            if (tokens[frames[frame].Opening].Text != "INDEX(" || frames[frame].Separators != 0) { return false; }
            var parent = frames.FindLastIndex(frame - 1, static candidate => candidate.Function);
            return parent >= 0 && frames[parent].Mapped?.Name == Sequence;
        }
        bool HasNumeralSyntax() => hasNumeralSyntax ??= source.Contains("ROMAN(", StringComparison.OrdinalIgnoreCase)
            || source.Contains("ARABIC(", StringComparison.OrdinalIgnoreCase)
            || source.Contains("DECIMAL(", StringComparison.OrdinalIgnoreCase)
            || source.Contains("BASE(", StringComparison.OrdinalIgnoreCase)
            || HasSignedRadixSyntax(source) || HasFunctionSyntax(source, "VALUE(")
            || HasFunctionSyntax(source, "CHAR(") || HasFunctionSyntax(source, "CODE(");

        bool IsWholeFormulaGroup(Frame frame, ReadOnlySpan<char> remainder)
        {
            // Extra parentheses around the complete comparison preserve its
            // shape. A later operand or enclosing function can change it.
            if (frame.Comparison < 0 || frame.Start != frames.Count - 1 || frames.Exists(static item => item.Function)) { return false; }
            foreach (var character in remainder)
            { if (character is not (')' or ' ' or '\t' or '\r' or '\n')) { return false; } }
            return true;
        }

        bool InScalarIndexContext() => InnermostMappedCall() is { } parent
            && (IsParityFunction(parent.Name) || IsMappedTextFunction(parent.Name));

        WorksheetIndexUse ReadWorksheetIndexUse()
        {
            if (!CanProjectWorksheetIndex()) { return WorksheetIndexUse.Native; }
            var last = frames.FindLastIndex(static frame => frame.Function);
            if (last < 0) { return WorksheetIndexUse.Scalar; }
            var frame = frames[last];
            return tokens[frame.Opening].Text switch
            {
                "ABS(" => WorksheetIndexUse.Scalar,
                "SUM(" => WorksheetIndexUse.SumRange,
                "ISREF(" => WorksheetIndexUse.ReferenceTest,
                "ISFORMULA(" => WorksheetIndexUse.FormulaTest,
                "IF(" or "IFERROR(" or "IFNA(" or "CHOOSE(" when InFormulaPresenceBranch() => WorksheetIndexUse.FormulaStatus,
                _ => WorksheetIndexUse.Native
            };
        }

        bool CanProjectWorksheetIndex()
            => !namedDefinition && !validationRange && !validationScalar && !InArrayCalculation() && DateCalendarSupported && NullYear == 1930;

        bool CanProjectOrdinaryIndex(MappedCall call, int closing)
        {
            if (call.WorksheetIndex == WorksheetIndexUse.Native || call.Arguments.Count is < 1 or > 3
                || !IsWorksheetIndexSource(call.Arguments[0], allowSingleCell: true) && !IsNamedFormulaPresenceIndexSource(call))
            { return false; }
            if (call.WorksheetIndex is WorksheetIndexUse.Scalar or WorksheetIndexUse.FormulaTest && TryScalarIndexCoordinates(call, out var row, out var column)
                && row <= int.MaxValue && column <= short.MaxValue) { return false; }
            if (call.WorksheetIndex == WorksheetIndexUse.ReferenceTest && call.Arguments.Count == 3
                && TryLiteralIndexPosition(call.Arguments[1], int.MaxValue, out _)
                && TryLiteralIndexPosition(call.Arguments[2], short.MaxValue, out _)) { return false; }

            var parent = frames.FindLastIndex(static frame => frame.Function);
            var following = source.AsSpan(closing + 1).TrimStart();
            var leading = call.Opening - 1;
            while (leading >= 0 && tokens[leading].Text == "(") { leading--; }
            for (var i = frames.Count - 1; i > Math.Max(parent, 0) && !following.IsEmpty && following[0] == ')'; i--)
            { following = following[1..].TrimStart(); }
            if (leading >= 0 && tokens[leading].Text is ":" or "!" or "~" || !following.IsEmpty && following[0] is ':' or '!' or '~')
            { return false; }
            if (call.WorksheetIndex == WorksheetIndexUse.Scalar) { return true; }
            return leading < frames[parent].Start && !following.IsEmpty && following[0] is ';' or ')';
        }
    }

    private string? Reference(string source, bool retainArea, out FormulaArea? area, out bool explicitRange, out bool scalarCell,
        out bool absentWorksheet)
    {
        area = null;
        explicitRange = false;
        scalarCell = false;
        absentWorksheet = false;
        if (source == "#REF!") { return source; }
        var problem = ReferenceSeparator(source, out var split);
        if (problem == ReferenceProblem.External) { return UnsupportedReference("External formula references are not implemented."); }
        if (problem != ReferenceProblem.None) { Invalid(); }
        explicitRange = split >= 0;
        var first = Endpoint(split < 0 ? source : source[..split]);
        var last = split < 0 ? first : Endpoint(source[(split + 1)..]);
        if (first is null || last is null) { return null; }
        if (first.Value.Shape != last.Value.Shape || split < 0 && first.Value.Shape != 0) { Invalid(); }
        if (first.Value.Sheet is { } firstSheet) { sheets.Reference(firstSheet); }
        if (last.Value.Sheet is { } lastSheet) { sheets.Reference(lastSheet); }
        var inheritedEnd = split >= 0 && last.Value.Sheet is null
            ? last.Value with { Sheet = first.Value.Sheet, FixedSheet = first.Value.FixedSheet } : last.Value;
        // Validation and relative definitions need the original geometry to bind
        // their ranges. They have their own rules for missing worksheets.
        var requiresGeometry = validationRange || namedReferenceSelector
            || namedDefinition && (!first.Value.Absolute || !inheritedEnd.Absolute);
        if (IsAbsentWorksheet(first.Value.Sheet, requiresGeometry) || IsAbsentWorksheet(last.Value.Sheet, requiresGeometry))
        {
            if (validationRange || namedReferenceSelector)
            { return UnsupportedReference("A worksheet reference names an absent sheet and requires a reference or range mapping."); }
            absentWorksheet = true;
            explicitRange = false;
            return split >= 0 ? "#NAME?" : ReferenceErrorFormula;
        }
        var consumer = InnermostMappedCall();
        if (inheritedEnd.Sheet is { } endSheet && !string.Equals(first.Value.Sheet ?? context.Sheet, endSheet, StringComparison.OrdinalIgnoreCase)
            && consumer is not null && IsPairedStatistic(consumer.Name))
        { return UnsupportedReference("Paired statistics require rectangular operands; three-dimensional ranges are omitted."); }
        scalarCell = IsSingleCell(first.Value, inheritedEnd);
        if (!scalarCell)
        {
            if (InAuthoredLet()) { return UnsupportedReference(AuthoredLetUnsupported); }
            if (consumer is { FinanceIndex: true, Arguments.Count: 0 }) { consumer.IndexHasArea = true; }
            if (consumer is not null && InFormulaPresenceBranch())
            { return UnsupportedReference("ISFORMULA requires a single-cell reference. Explicit area arguments have no qualified mapping."); }
            if (consumer is { Name: "N" or "T" })
            { return UnsupportedReference(consumer.Name + " arguments require scalar values; explicit area arguments have no qualified mapping."); }
            if (InScalarBranchArgument() && !ReducesArea())
            { return UnsupportedReference("IFS and SWITCH require scalar arguments. Explicit areas have no qualified mapping."); }
            if (InScalarStatisticArgument() && !ReducesArea())
            { return UnsupportedReference("Scalar statistic arguments have no qualified mapping for explicit areas."); }
            if (InExtendedLookupScalarArgument() && !ReducesArea())
            { return UnsupportedReference("Extended lookup keys and fallbacks require scalar values. Explicit areas have no qualified mapping."); }
            if (InSearchArgument() && !ReducesArea())
            { return UnsupportedReference("SEARCH requires scalar arguments. Explicit areas have no qualified mapping."); }
            if (InBitwiseArgument() && !ReducesArea())
            { return UnsupportedReference("Bitwise functions require scalar arguments. Explicit areas have no qualified mapping."); }
            if (!RegisterDepreciationArea(consumer, first.Value, inheritedEnd)
                && !RegisterFutureValueIrrRange(consumer, first.Value, inheritedEnd)
                && ScalarFunctionRequirement(allowCombinatorialArrays: true) is { } scalar && !ReducesArea())
            { return UnsupportedReference(scalar + " Explicit areas have no qualified mapping."); }
        }
        if (IsLookupIndex(consumer) && !scalarCell)
        { return UnsupportedReference("Lookup result indexes require a scalar value; explicit areas are omitted."); }
        if (IsForecastPoint(consumer) && (first.Value.Shape != 0 || first.Value.Column != inheritedEnd.Column || first.Value.Row != inheritedEnd.Row))
        { return UnsupportedReference("A forecast point requires a scalar value; explicit areas are omitted."); }
        if (validationRange && !SupportedValidationRange(first.Value, inheritedEnd)) { return null; }
        if (validationRange && !validationScalar) { area = new(first.Value, inheritedEnd); }
        if (namedDefinition && (!first.Value.Absolute || !inheritedEnd.Absolute))
        {
            var enclosing = frames.FindLast(static frame => HasMatrixOperands(frame.Mapped?.Name)).Mapped;
            if (enclosing is not null)
            { return UnsupportedReference("A relative reference in a defined " + enclosing.Name + " expression has no qualified mapping."); }
            var offsetDefinition = InOffsetDefinition();
            if (retainArea || IsReferenceQuery(consumer?.Name) || offsetDefinition) { area = new(first.Value, inheritedEnd); }
            return NamedReference(first.Value, inheritedEnd, split >= 0, offsetDefinition);
        }
        if (retainArea || mappedFunctions != 0 || InComparisonIndexSource()) { area = new(first.Value, inheritedEnd); }
        var sheet = first.Value.Sheet;
        if (last.Value.Sheet is { } end && !string.Equals(end, sheet, StringComparison.OrdinalIgnoreCase)) { sheet = (sheet ?? context.Sheet) + ":" + end; }
        var result = (sheet is null ? "" : QuoteSheet(sheet) + "!") + first.Value.Address;
        return split < 0 ? result : result + ":" + last.Value.Address;
    }

    private bool IsAbsentWorksheet(string? name, bool requiresGeometry)
        => name is not null && (!requiresGeometry || name.StartsWith(SpreadsheetFormulas.NamedSelectorSheetPrefix, StringComparison.OrdinalIgnoreCase))
            && !lookupNames.ContainsWorksheet(name);

    private bool InComparisonIndexSource()
    {
        var index = frames.FindLastIndex(static frame => frame.Function);
        return index >= 0 && frames[index] is { ComparisonSelectionArguments.Count: 0 } call
            && tokens[call.Opening].Text == "INDEX(";
    }

    private ReferenceEnd? Endpoint(string source)
    {
        var (address, problem) = ParseEndpoint(source);
        switch (problem)
        {
            case ReferenceProblem.Malformed: Invalid(); break;
            case ReferenceProblem.InvalidSheet: return UnsupportedEndpoint("A referenced sheet or subtable has no supported XLSX identity.");
            case ReferenceProblem.QuotedLength: Limit("A quoted name exceeds the XLSX formula-length bound."); break;
            case ReferenceProblem.ColumnLimit: Limit("A formula reference exceeds the XLSX column bound."); break;
            case ReferenceProblem.RowLimit: Limit("A formula reference exceeds the XLSX row bound."); break;
            case ReferenceProblem.CoordinateLimit: Limit("A formula reference exceeds the XLSX coordinate bounds."); break;
        }
        return address;
    }

    public static bool IsName(string name) => IsName(name, calcProducer: false);

    public static bool IsName(string name, bool calcProducer)
    {
        if (name.Length == 0 || name.Length > 255 || !(char.IsLetter(name[0]) || name[0] == '_')
            || name.Any(c => !char.IsLetterOrDigit(c) && c != '_')
            || name.Equals("R", StringComparison.OrdinalIgnoreCase) || name.Equals("C", StringComparison.OrdinalIgnoreCase)
            || name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || name.Equals("FALSE", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("_xlnm", StringComparison.OrdinalIgnoreCase)) { return false; }
        // Calc can declare A1-shaped names outside Excel's cell grid.
        var index = 0;
        while (index < name.Length && char.IsAsciiLetter(name[index])) { index++; }
        if (index > 0 && index < name.Length && name.AsSpan(index).IndexOfAnyExceptInRange('0', '9') < 0)
        {
            if (!calcProducer) { return false; }
            if (index > 3) { return true; }
            var column = 0;
            foreach (var letter in name.AsSpan(0, index)) { column = column * 26 + char.ToUpperInvariant(letter) - 'A' + 1; }
            var rowDigits = name.AsSpan(index).TrimStart('0');
            return column > SheetGeometry.MaxColumns || rowDigits.IsEmpty
                || !int.TryParse(rowDigits, NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row > SheetGeometry.MaxRows;
        }
        if (name[0] is 'R' or 'r')
        {
            index = 1;
            while (index < name.Length && char.IsAsciiDigit(name[index])) { index++; }
            if (index < name.Length && name[index] is 'C' or 'c' && index > 1
                && index + 1 < name.Length && name.AsSpan(index + 1).IndexOfAnyExceptInRange('0', '9') < 0) { return false; }
        }
        return true;
    }

    public static bool IsError(string value) => Errors.Contains(value, StringComparer.Ordinal);

    private static bool IdentifierCharacter(char character) => char.IsLetterOrDigit(character) || character is '_' or '.';

    private static bool HasFunctionSyntax(string formula, string opening)
    {
        var remaining = formula.AsSpan();
        while (remaining.IndexOf(opening, StringComparison.OrdinalIgnoreCase) is var index && index >= 0)
        {
            if (index == 0 || !IdentifierCharacter(remaining[index - 1])) { return true; }
            remaining = remaining[(index + opening.Length)..];
        }
        return false;
    }

    private bool HasComposedTextSyntax(string formula)
    {
        Span<char> name = stackalloc char[TextJoin.Length];
        for (var index = 0; index < formula.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var character = formula[index];
            if (character is '"' or '\'')
            {
                SkipQuoted(formula, ref index);
                index--;
            }
            else if (character == '(')
            {
                var start = index;
                while (start > 0 && IdentifierCharacter(formula[start - 1])) { start--; }
                var length = index - start;
                if (length > 0 && length <= name.Length && formula.AsSpan(start, length).ToUpperInvariant(name) is var written
                    && written > 0 && ComposesTextArguments(name[..written])) { return true; }
            }
        }
        return false;
    }

    private static bool ContainsUnquotedPowerSyntax(ReadOnlySpan<char> source)
    {
        if (!source.Contains('^') && !source.Contains("POWER", StringComparison.OrdinalIgnoreCase)) { return false; }
        var index = 0;
        var start = 0;
        while (index < source.Length)
        {
            if (source[index] is not ('"' or '\'')) { index++; continue; }
            if (HasPowerHint(source[start..index])) { return true; }
            SkipQuoted(source, ref index);
            start = index;
        }
        return HasPowerHint(source[start..]);

        static bool HasPowerHint(ReadOnlySpan<char> text) =>
            text.Contains('^') || text.Contains("POWER", StringComparison.OrdinalIgnoreCase);
    }

    private static void SkipQuoted(ReadOnlySpan<char> expression, ref int index)
    {
        var quote = expression[index++];
        while (index < expression.Length)
        {
            if (expression[index++] != quote) { continue; }
            if (index == expression.Length || expression[index] != quote) { return; }
            index++;
        }
    }

    private string RenderFormulaReferenceErrors(string expression)
    {
        const string literal = "#REF!";
        if (!expression.Contains(literal, StringComparison.Ordinal)) { return expression; }
        StringBuilder? output = null;
        var start = 0;
        var index = 0;
        // Keep authored errors recognizable to the compiler. Expand only the
        // finished expression because Calc imports the XLSX literal as #NAME?.
        while (index < expression.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (expression[index] is '"' or '\'')
            {
                SkipQuoted(expression, ref index);
                continue;
            }
            if (!expression.AsSpan(index).StartsWith(literal, StringComparison.Ordinal))
            { index++; continue; }
            (output ??= new StringBuilder(expression.Length)).Append(expression.AsSpan(start, index - start))
                .Append(ReferenceErrorFormula);
            index += literal.Length;
            start = index;
        }
        return output is null ? expression : output.Append(expression.AsSpan(start)).ToString();
    }

    private string Quoted(string source, ref int position)
    {
        var (name, problem) = ParseQuoted(source, ref position);
        if (problem == ReferenceProblem.QuotedLength) { Limit("A quoted name exceeds the XLSX formula-length bound."); }
        if (name is null) { Invalid(); return ""; }
        return name;
    }
    private static bool ValidSheet(string name) => name.Length <= 31 && name.Length != 0 && name[0] != '\'' && name[^1] != '\''
        && name.AsSpan().IndexOfAny("[]:*?/\\") < 0 && !name.Any(c => c < ' ');
    internal static string QuoteSheet(string name) => "'" + name.Replace("'", "''", StringComparison.Ordinal) + "'";

    private void FinishArgument(Frame frame, bool noLaterErrorInspector, bool hasSavedReferenceError)
    {
        if (hasSavedReferenceError) { RewriteSavedReferenceArgument(frame); }
        if (usesGeneratedText && !frame.Union) { ComposeTextConcatenation(frame.Start); }
        if (frame.Mapped is null) { frame.ComparisonSelectionArguments?.Add((frame.Start, tokens.Count)); }
        if (frame.Mapped is { } call)
        {
            if (!IsSequenceAggregate(call.Name) && !IsMultipleCriteria(call.Name) && !ComposesNativeArguments(call.Name) && !IsScalarFinance(call.Name)
                && call.Name is not ("IF" or "AND" or "OR" or "CHOOSE" or "SHEETS" or "SUMPRODUCT" or "SUBTOTAL" or "MULTINOMIAL" or "GCD" or "LCM" or "NPV"
                    or AuthoredAggregate or AuthoredLet
                    or TextJoin or Concat or Concatenate or Ifs or Switch or XLookup or SortBy or ChooseRows or ChooseColumns
                    or HStack or VStack or ToCol or ToRow or WrapCols or WrapRows or TextBefore or TextAfter or TextSplit)
                && call.Arguments.Count == (call.Name == "OFFSET" ? 5 : IsDistributionFunction(call.Name) ? DistributionArity(call.Name).Maximum : 4)) { Invalid(); }
            if (noLaterErrorInspector && call.Name is HStack or VStack)
            { call.StackEagerFrom ??= call.Arguments.Count; }
            if (!noLaterErrorInspector && call.Arguments.Count == 0 && call.Name is "MATCH" or "VLOOKUP" or "HLOOKUP")
            { call.LookupKeyErrorInspected = true; }
            call.Arguments.Add((frame.Start, tokens.Count));
        }
        if (!frame.Function || !frame.Union) { return; }
        tokens[frame.Start] = tokens[frame.Start] with { Before = true };
        tokens[^1] = tokens[^1] with { After = true };
        characters += 2; CheckLength();
    }

    private void RewriteSavedReferenceArgument(Frame frame)
    {
        var (start, end) = Unwrap((frame.Start, tokens.Count));
        if (IsBrokenIntersection(start, end))
        {
            // The intersection tests geometry. A broken endpoint fails before
            // either valid cell's value can be read.
            ReplaceTail(frame.Start, ReferenceErrorFormula, false);
            return;
        }
        if (end == start + 1 && tokens[start].Text == "#REF!" && frame.Function
            && InPositionReferenceArgument(frames.Count - 1))
        { ReplaceTail(frame.Start, InvalidReferenceArgument, false); }

        bool IsBrokenIntersection(int first, int last)
        {
            if (last - first < 3) { return false; }
            var operation = Math.Max(first, tokens[first].GroupEnd) + 1;
            if (operation >= last - 1 || tokens[operation].Text != " ") { return false; }
            var (left, leftEnd) = Unwrap((first, operation));
            var (right, rightEnd) = Unwrap((operation + 1, last));
            if (leftEnd != left + 1 || rightEnd != right + 1) { return false; }
            var a = tokens[left];
            var b = tokens[right];
            return a.Text == "#REF!" && (b.Text == "#REF!" || b.Area is not null)
                || b.Text == "#REF!" && a.Area is not null;
        }
    }

    private bool InPositionReferenceArgument(int frameIndex)
    {
        for (var index = frameIndex; index > 0; index--)
        {
            var enclosing = frames[index];
            if (!enclosing.Function) { continue; }
            if (tokens[enclosing.Opening].Text is "ROW(" or "COLUMN(")
            { return enclosing.Separators == 0; }
            if (enclosing.Separators == 0 || tokens[enclosing.Opening].Text is not ("IF(" or "CHOOSE(")) { return false; }
        }
        return false;
    }
    private bool DirectHorizontalListConsumer(ReadOnlySpan<char> tail)
    {
        // Only a complete worksheet SUM or scalar INDEX consuming this name directly
        // was qualified for admission alongside two independent list recipients.
        if (namedDefinition || validationScalar || validationRange || authoredMatrix is not null
            || frames.Count != 2 || tokens.Count != 1 || frames[1].Opening != 0)
        { return false; }
        if (tokens[0].Text == "SUM(") { return tail.Trim().SequenceEqual(")"); }
        if (tokens[0].Text != "INDEX(") { return false; }
        tail = tail.Trim();
        if (tail.Length < 5 || tail[0] != ';' || tail[^1] != ')') { return false; }
        var arguments = tail[1..^1];
        var separator = arguments.IndexOf(';');
        return separator >= 0 && arguments[..separator].Trim().SequenceEqual("1")
            && int.TryParse(arguments[(separator + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var column)
            && column is > 0 and <= SheetGeometry.MaxColumns;
    }

    private void Add(string text) => Add(text, null, numeric: false);
    private void Add(string text, FormulaArea? area, bool numeric)
    {
        characters = checked(characters + text.Length);
        CheckLength();
        tokens.Add(new(text, false, false, numeric, 0, area));
    }

    private void ReplaceTail(int start, string text, bool numeric)
        => ReplaceTail(start, text, numeric, null, 0);

    private void ReplaceTail(int start, string text, bool numeric, IndexComparison? comparison)
        => ReplaceTail(start, text, numeric, comparison, 0);

    private void ReplaceTail(int start, string text, bool numeric, IndexComparison? comparison, int dateValueLength)
    {
        for (var index = start; index < tokens.Count; index++)
        {
            var token = tokens[index];
            var length = token.IndexComparison?.Length ?? token.Text.Length;
            characters -= length + (token.Before ? 1 : 0) + (token.After ? 1 : 0);
            if (token.IndexComparison is not null) { deferredIndexCharacters -= length; }
            deferredDateValueCharacters -= token.DateValueLength;
        }
        tokens.RemoveRange(start, tokens.Count - start);
        if (comparison is null)
        {
            deferredDateValueCharacters += dateValueLength;
            Add(text, null, numeric);
            if (dateValueLength != 0) { tokens[^1] = tokens[^1] with { DateValueLength = dateValueLength }; }
            return;
        }
        // Once the scalar renderings outgrow the cell, keep the operands for
        // composition without retaining every expanded scalar program.
        deferredIndexCharacters += comparison.Length;
        characters = checked(characters + comparison.Length);
        CheckLength();
        tokens.Add(new(characters <= MaxFormulaLength ? text : "", false, false, numeric, 0, null) { IndexComparison = comparison });
    }
    private void CheckLength()
    {
        var length = characters - deferredIndexCharacters - deferredDateValueCharacters;
        if (length <= MaxFormulaLength) { return; }
        if (length - deferredPowerChoiceCharacters > MaxFormulaLength) { Limit(FormulaLengthError); }
        expandedPowerChoiceOverlength = true;
    }
    private CellFormula? Unsupported(string message) { RequireOriginalPowerChoiceLength(); context.Unsupported(message); return null; }
    private string? UnsupportedReference(string message) { RequireOriginalPowerChoiceLength(); context.Unsupported(message); return null; }
    private ReferenceEnd? UnsupportedEndpoint(string message) { RequireOriginalPowerChoiceLength(); context.Unsupported(message); return null; }
    private void Invalid() { RequireOriginalPowerChoiceLength(); context.Invalid("The formula expression or reference is malformed."); }
    private void Limit(string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
        expandedPowerChoiceOverlength ? FormulaLengthError : message);
    private readonly record struct Token(string Text, bool Before, bool After, bool Numeric, int GroupEnd, FormulaArea? Area)
    {
        public bool WeekendMask { get; init; }
        public bool ConstantArray { get; init; }
        public string? ScaledSubnormalArray { get; init; }
        public bool ExplicitRange { get; init; }
        public double? AuthoredNumber { get; init; }
        public bool UnionOperator { get; init; }
        public bool ReferenceIntersectionOperator { get; init; }
        public bool ReturnsText { get; init; }
        public string? AuthoredLiteral { get; init; }
        public AuthoredTextChoices? AuthoredTextChoices { get; init; }
        public int? TextSplitLengthBound { get; init; }
        public bool ReturnsLogical { get; init; }
        public LetProgram? ConditionalType { get; init; }
        public bool MaterializedValues { get; init; }
        public WideSumProductResult WideSumProduct { get; init; }
        public MatrixValueKind MatrixValue { get; init; }
        public bool SortReturnsNumeric { get; init; }
        public bool MayReturnArray { get; init; }
        public bool ScalarCell { get; init; }
        public bool MayReturnReference { get; init; }
        public bool OffsetReference { get; init; }
        public bool LookupArrayResult { get; init; }
        public string? LegacyLookupDisplay { get; init; }
        public string? LookupArrayMaterialization { get; init; }
        public string? LookupQuery { get; init; }
        public bool OffsetArrayPredicate { get; init; }
        public OffsetChoice? OffsetChoice { get; init; }
        public bool AbsentWorksheetError { get; init; }
        public bool ContainsAbsentWorksheet { get; init; }
        public bool AuthoredReference { get; init; }
        public bool ResolvedReferenceError { get; init; }
        public int QualifiedFailedReferenceChoiceEnd { get; init; }
        public AbsentWorksheetResult? AbsentWorksheetCell { get; init; }
        public int AbsentWorksheetSelectionEnd { get; init; }
        public ConditionalSumUnion? ConditionalSumUnion { get; init; }
        public ConditionalSumChoice? ConditionalSumChoice { get; init; }
        public NativeReferenceCall? ReferenceCall { get; init; }
        public OffsetChoice? ProjectedListChoice { get; init; }
        public bool VectorListReference { get; init; }
        public bool PositiveListOrdinal { get; init; }
        public bool DefinedName { get; init; }
        public string? ReferenceTest { get; init; }
        public bool ScalarComparison { get; init; }
        public bool ScalarPower { get; init; }
        public DeferredComparison? DeferredComparison { get; init; }
        public IndexComparison? IndexComparison { get; init; }
        public int DateValueLength { get; init; }
        public int NativeScalarEnd { get; init; }
        public ScalarResult NativeScalarResult { get; init; }
        public int MixedIfConditionEnd { get; init; }
        public bool FinanceIndexSelection { get; init; }
        public string? FinanceSelectionFailure { get; init; }
        public FinanceIndexSlice? FinanceSlice { get; init; }
        public CashFlowKind PeriodicCashFlow { get; init; }
        public PeriodicSelection? CashFlowSelection { get; init; }
        public LetProgram? GeneratedLet { get; init; }
        public string? CalcSelector { get; init; }
        public SheetSelection? SheetSelection { get; init; }
        public bool ScalarSheetSelector { get; init; }
        public bool SingleSheetSelector { get; init; }
        public FormulaPresenceStatus? PresenceStatus { get; init; }
        public ComparisonSelection? ComparisonSelection { get; init; }
        public ComparisonIndex? ComparisonIndex { get; init; }
        public int ComparisonSelectionEnd => ComparisonSelection?.End ?? ComparisonIndex?.End ?? 0;
        public PermutationFactor? ProductFactor { get; init; }
        public (int Rows, int Columns)? ComputedExtent { get; init; }
        public bool NumericLiteral => TryNumericLiteral(out _);

        public bool TryNumericLiteral(out double value)
        {
            if (AuthoredNumber is { } authored) { value = authored; return true; }
            value = 0;
            return Numeric && TryFiniteNumber(Text, out value);
        }
    }
    private enum MatrixValueKind { None, Constructed, Inverse, Transposed }
    private enum WideSumProductResult : byte { None, Direct, NumericChoice }
    private readonly record struct Frame(int Opening, int Start, int Separators, int UnionCount, MappedCall? Mapped)
    {
        public bool Function => Opening >= 0;
        public bool Union => UnionCount != 0;
        public int AbsentAtOpen { get; init; }
        public int ReferenceTermStart { get; init; } = -1;
        public bool HasReferenceTermOperator { get; init; }
        public FailedReferenceChoicePosition FailedGeometryChoice { get; init; }
        public int TermStart { get; init; } = -1;
        public int Power { get; init; } = -1;
        public int Comparison { get; init; } = -1;
        public bool HasUnknownScalarArgument { get; init; }
        public int IfConditionEnd { get; init; }
        public bool QualifiedMathChooseSelector { get; init; }
        public List<MathClassifierOperand>? ClassifyingMathBranches { get; init; }
        public ScalarResult ScalarThen { get; init; }
        public List<(int Start, int End)>? ComparisonSelectionArguments { get; init; }
    }
    private static readonly string[] Errors = ["#DIV/0!", "#NAME?", "#N/A", "#NULL!", "#NUM!", "#REF!", "#VALUE!"];
    private static bool IsSequenceAggregate(string name) => name is "MEDIAN" or "STDEV" or "STDEVP" or "VAR" or "VARP"
        or "AVEDEV" or "DEVSQ" or "SKEW" or "SKEWP" or "KURT" or "MODE" or "XOR" || IsMean(name) || IncludesTextAndLogicals(name);
    private static bool IncludesTextAndLogicals(string name) => name is "AVERAGEA" or "MINA" or "MAXA" or "STDEVA" or "STDEVPA" or "VARA" or "VARPA";
    private static bool IsMean(string name) => name is "GEOMEAN" or "HARMEAN";
    private static bool IsOrderStatistic(string name) => name is "SMALL" or "LARGE" or "TRIMMEAN" || IsQuantile(name);
    private static bool IsQuantile(string name) => name is "PERCENTILE" or "QUARTILE"
        or "COM.MICROSOFT.PERCENTILE.INC" or "COM.MICROSOFT.QUARTILE.INC"
        or "COM.MICROSOFT.PERCENTILE.EXC" or "COM.MICROSOFT.QUARTILE.EXC";
    private static bool IsRank(string name) => name is "RANK" or "COM.MICROSOFT.RANK.EQ" or "COM.MICROSOFT.RANK.AVG";
    private static bool IsPercentRank(string name) => name is "PERCENTRANK" or "COM.MICROSOFT.PERCENTRANK.INC" or "COM.MICROSOFT.PERCENTRANK.EXC";
    private static bool IsPairedStatistic(string name) => name is "CORREL" or "PEARSON" or "COVAR"
        or "SLOPE" or "INTERCEPT" or "RSQ" or "FORECAST" or "STEYX" || IsPairedSquare(name);
    private static bool IsPairedSquare(string name) => name is "SUMX2MY2" or "SUMX2PY2" or "SUMXMY2";
    private MappedCall? InnermostMappedCall()
    {
        if (mappedFunctions == 0) { return null; }
        var function = frames.FindLastIndex(static frame => frame.Function);
        return function < 0 ? null : frames[function].Mapped;
    }
    private static bool IsStatisticDataArgument(MappedCall call)
        => IsRank(call.Name) ? call.Arguments.Count == 1 : (IsOrderStatistic(call.Name) || IsPercentRank(call.Name)) && call.Arguments.Count == 0;
    private bool InScalarBranchArgument() => mappedFunctions != 0 && frames.Any(static frame => frame.Mapped?.Name is Ifs or Switch);
    private bool InSearchArgument() => mappedFunctions != 0 && frames.Any(static frame => frame.Mapped?.Name == "SEARCH");
    private static bool IsMappedScalarMath(string name) => IsMappedTrigonometricFunction(name) || IsFactorial(name)
        || IsCombinatorialFunction(name) || IsStepComparison(name) || IsParityFunction(name)
        || IsQuotientFunction(name) || IsDirectedRounding(name) || IsScalarFinance(name);
    private static bool IsMappedTextFunction(string name) => name is "CHAR" or "CODE" or "CLEAN" or "DOLLAR" or "FIXED" or "TEXT" or "UNICHAR" or "NUMBERVALUE";
    private static bool IsMappedScalarFunction(string name) => IsMappedTextFunction(name) || IsMappedScalarMath(name);
    private string? ScalarFunctionRequirement(bool allowCombinatorialArrays)
    {
        if (mappedFunctions == 0) { return null; }
        var permitsArray = allowCombinatorialArrays && InArrayCalculation();
        if (frames.FindLast(frame => frame.Mapped is { } call && IsMappedScalarFunction(call.Name)
            && (!permitsArray || !IsArrayCombinatorialFunction(call.Name))).Mapped is not { } consumer)
        { return null; }
        if (IsCombinatorialFunction(consumer.Name) || IsStepComparison(consumer.Name)
            || IsQuotientFunction(consumer.Name) || IsDirectedRounding(consumer.Name) || IsScalarFinance(consumer.Name))
        { return consumer.Name + " requires scalar arguments."; }
        return IsFactorial(consumer.Name) || IsParityFunction(consumer.Name) || IsMappedTextFunction(consumer.Name) ? consumer.Name + " requires a scalar argument."
            : "These trigonometric functions require scalar arguments.";
    }

    private bool InScalarStatisticArgument() => frames.Any(static frame => frame.Mapped is { } call
        && (IsRank(call.Name) && call.Arguments.Count is 0 or 2
            || IsPercentRank(call.Name) && call.Arguments.Count is 1 or 2
            || IsOrderStatistic(call.Name) && call.Arguments.Count == 1));
    private static bool IsLookupIndex(MappedCall? call) => call is { Name: "VLOOKUP" or "HLOOKUP", Arguments.Count: 2 };
    private static bool IsForecastPoint(MappedCall? call) => call is { Name: "FORECAST", Arguments.Count: 0 };
    private static bool IsPairedData(MappedCall call) => IsPairedStatistic(call.Name) && !IsForecastPoint(call);
    private static bool IsAggregate(string name)
        => IsSequenceAggregate(name) || IsOrderStatistic(name) || IsPairedStatistic(name) || IsRank(name) || IsPercentRank(name) || name == "SUMPRODUCT";
    private static bool IsDateTimeFunction(string name)
        => name is "TIME" or "DATE" or "DATEDIF" or "DAYS" or "DAYS360" or "YEARFRAC" or "EDATE" or "EOMONTH" or "HOUR" or "MINUTE" or "SECOND"
            or "TODAY" or "NOW" or "DATEVALUE" or "TIMEVALUE" or "YEAR" or "MONTH" or "DAY" or "WEEKDAY" or "WEEKNUM" or "ISOWEEKNUM"
            || IsBusinessDayFunction(name) || IsCalcCalendarAddIn(name);
    private static readonly HashSet<string> FunctionNames = new(StringComparer.Ordinal)
    {
        "SUM", "AVERAGE", "MIN", "MAX", "COUNT", "COUNTA", "COUNTBLANK", "PRODUCT", "SUMSQ",
        "ABS", "POWER", "MOD", "INT", "TRUNC", "ROUND", "ROUNDUP", "ROUNDDOWN", "SIGN",
        "SIN", "COS", "TAN", "ATAN", "ATAN2", "PI",
        "AND", "OR", "NOT", "TRUE", "FALSE", "IF", "IFERROR", "ISERROR", "ISERR", "ISNA", "ISNUMBER",
        "ISTEXT", "ISLOGICAL", "ISBLANK", "ISNONTEXT", "NA", "LEN", "LEFT", "RIGHT", "MID", "LOWER",
        "UPPER", "TRIM", "EXACT", "REPLACE", "REPT", "SUBSTITUTE", "FIND", "ROW", "COLUMN",
        "ROWS", "COLUMNS", "INDEX", "CHOOSE"
    };
}
