using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    // Excel expands these criteria folds' eight fixed scientific literals by 66
    // characters on XLSX save. Leave 30 more for small changes to their references.
    private const int CriteriaExcelSaveLengthAllowance = 66 + 30;

    private const string MinIfs = "COM.MICROSOFT.MINIFS";
    private const string MaxIfs = "COM.MICROSOFT.MAXIFS";
    private enum CriteriaPresence { None, Blank, Occupied }

    private static bool IsCriteriaFunction(string name)
        => name is "COUNTIF" or "SUMIF" or "AVERAGEIF" || IsMultipleCriteria(name);

    private static bool IsMultipleCriteria(string name)
        => name is "COUNTIFS" or "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs;

    private string? CompileCriteria(MappedCall call, bool wholeCell)
    {
        if (IsMultipleCriteria(call.Name)) { return CompileMultipleCriteria(call, wholeCell); }
        if (call.Arguments.Count is < 2 or > 3 || call.Name == "COUNTIF" && call.Arguments.Count != 2) { Invalid(); }
        if (call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (PartialCellMatching)
        {
            return (wholeCell ? TryCompileSinglePartialTextCriterion(call, 0) : null)
                ?? UnsupportedReference("Matching formulas require supported calculation settings; the formula is omitted.");
        }
        var source = StaticArea(call.Arguments[0]);
        if (source is null) { return null; }
        var (reference, bounds) = source.Value;
        var sum = reference;
        FormulaArea? sumBounds = null;
        if (call.Arguments.Count == 3)
        {
            var destination = StaticArea(call.Arguments[2]);
            if (destination is null) { return null; }
            sumBounds = destination.Value.Area;
            (reference, sum) = AlignCriteriaAreas(bounds, sumBounds);
        }
        if (wholeCell && call.Name is ("AVERAGEIF" or "SUMIF")
            && TryCompileLiveOrderedImplicitReduction(call, reference) is { } implicitReduction) { return implicitReduction; }
        if (wholeCell && TryCompileLiveOrderedCriteria(call, reference, sum) is { } ordered) { return ordered; }
        if (wholeCell && TryCompileProjectedCriteriaValues(call) is { } projected) { return projected; }
        if (wholeCell && TryCompileLiveOrderedArea(call, reference, bounds) is { } orderedArea) { return orderedArea; }
        if (wholeCell && TryCompileLiveNumericEquality(call, reference, bounds) is { } equality) { return equality; }
        if (wholeCell && TryCompileImplicitNumericEqualityReduction(call, reference, bounds) is { } numericReduction) { return numericReduction; }
        if (wholeCell && TryCompileCertifiedTextNumericCountIf(call, reference, bounds) is { } certified) { return certified; }
        if (wholeCell && TryCompileLiveCellCriterion(call, reference, sum, bounds, sumBounds) is { } live) { return live; }
        var predicate = CriteriaPredicate(call.Arguments[1], reference, out var predicateDepth);
        if (predicate is null) { return null; }
        var guardReference = wholeCell && call.Name == "COUNTIF" && !namedDefinition && !validationScalar && !validationRange
            && !InArrayCalculation() && IsDirectLocalCriteriaArea(call.Arguments[0]);
        var expression = CompileCriteriaResult(call.Name, predicate, sum, predicateDepth);
        if (!guardReference) { return expression; }

        // Criteria masks intentionally ignore errors in live cells. Preserve a lost range
        // separately so deleting the whole input cannot look like an empty set of matches.
        var guarded = GuardCriteriaReference($"ISREF({reference})", expression);
        return guarded.Length <= MaxFormulaLength && FitsNesting(guarded) ? guarded : expression;
    }

    private string? TryCompileLiveOrderedCriteria(MappedCall call, string range, string values)
    {
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation()
            || call.Name is not ("COUNTIF" or "SUMIF") || !VectorLength(call.Arguments[0], out var height)
            || call.Name == "SUMIF" && (call.Arguments.Count != 3 || !VectorLength(call.Arguments[2], out var valueHeight) || valueHeight != height))
        { return null; }

        if (ReadLiveOrderedCriterion(call, 1) is not { } criterion) { return null; }
        var (comparison, input, _, _) = criterion;
        var native = call.Name == "COUNTIF" ? NativeCall(call.Name, [range, criterion.Text])
            : NativeCall(call.Name, [range, criterion.Text, values]);
        var excel = CompileLiveOrderedCriteriaResult(call, range, values, comparison, input, null);
        var expression = $"IF({CalcRegexAvailable},{native},IF(ISERROR({input}),{input},{excel}))";
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string? TryCompileProjectedCriteriaValues(MappedCall call)
    {
        if (call.Name is not ("SUMIF" or "AVERAGEIF") || call.Arguments.Count != 3 || !IsCalcWorksheetFormula()
            || DirectCriteriaArea(call.Arguments[0]) is not { } criteria || !IsForwardCriteriaArea(criteria) || !SameWorksheet(criteria)
            || DirectCriteriaArea(call.Arguments[2]) is not { } value || !SameWorksheet(value)
            || value.First.Row > value.Last.Row || value.First.Column > value.Last.Column)
        { return null; }

        var ordered = ReadLiveOrderedCriterion(call, 1);
        (string Input, string? Reference, string Text) criterion;
        if (ordered is { } orderedCriterion)
        { criterion = (orderedCriterion.Input, orderedCriterion.Reference, orderedCriterion.Text); }
        else if (IsDirectLocalCriteriaArea(call.Arguments[0]) && ReadBareNumericCriterion(call, 1, allowQualified: true) is { } numeric)
        { criterion = (numeric.Input, numeric.Reference, numeric.Input); }
        else if (ReadExplicitNumericCriterion(call) is { } literal)
        { criterion = (literal, null, literal); }
        else { return null; }

        var height = criteria.Last.Row - criteria.First.Row + 1;
        var width = criteria.Last.Column - criteria.First.Column + 1;
        if ((long)height * width > SheetGeometry.MaxRows) { return null; }

        var range = TokenText(call.Arguments[0]);
        var anchor = TokenText(call.Arguments[2]);
        var native = NativeCall(call.Name, [range, criterion.Text, anchor]);
        var binding = 0;
        var scope = new LetScope("_xlpm.", nested: false, () => "_xlpm.g" + Dimension(++binding));
        // The third argument owns the top-left reference. Its authored width and
        // height do not constrain the live projection, but the worksheet grid does.
        var firstValue = $"INDEX({anchor},1,1)";
        var projectedRows = $"MIN(ROWS({range}),{Dimension(SheetGeometry.MaxRows)}-ROW({firstValue})+1)";
        var projectedColumns = $"MIN(COLUMNS({range}),{Dimension(SheetGeometry.MaxColumns)}-COLUMN({firstValue})+1)";
        var projected = scope.Bind("projected", $"OFFSET({anchor},0,0,{projectedRows},{projectedColumns})");
        Func<string, string> select;
        if (ordered is { } order)
        {
            var matches = scope.Bind("matches", BindOrderedCriteriaMatch(scope, range, order.Comparison, criterion.Input, separateValues: false));
            select = indices => $"INDEX({matches},{indices})";
        }
        else { select = BindBareNumericSelection(scope, range, criterion.Input); }
        const string samples = "_xlpm.val";
        BindSelectedCriteriaArea(scope, projected, samples, select, bindCoordinates: true);
        var reduction = scope.Finish(CompileSelectedCriteriaAreaReduction(call.Name, samples, compactVector: true), logical: false, out _);
        var excel = $$"""IF(ROWS({{range}})*COLUMNS({{range}})<={{Dimension(SheetGeometry.MaxRows)}},{{reduction}},VALUE("range size"))""";
        var valueReference = $"AND(ISREF({range}),ISREF({anchor}))";
        var result = $"IF({CalcRegexAvailable},{native},{GuardCriteriaReference(valueReference, excel)})";
        var input = criterion.Input;
        var checkedInput = $"IF(ISERROR({input}),{input},{result})";
        var expression = criterion.Reference is { } reference
            ? GuardCriteriaReference($"ISREF({reference})", checkedInput) : result;
        if (expression.Length > MaxFormulaLength - CriteriaExcelSaveLengthAllowance || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        var comparison = ordered is not null ? "ordered" : criterion.Reference is null ? "explicit localized numeric equality" : "numeric equality";
        context.Unsupported($"The XLSX {call.Name} retains its live {comparison} criterion and top-left value projection. Excel can retain #REF! after a deleted reference where Calc reports Err:504 on reopen.");
        return expression;
    }

    private string? TryCompileLiveOrderedArea(MappedCall call, string range, FormulaArea bounds)
    {
        if (!IsCalcWorksheetFormula() || call.Arguments.Count != 2
            || DirectCriteriaArea(call.Arguments[0]) is not { } direct || !SameWorksheet(direct)
            || !IsForwardCriteriaArea(bounds) || bounds.First.Column == bounds.Last.Column
            || (long)(bounds.Last.Row - bounds.First.Row + 1) * (bounds.Last.Column - bounds.First.Column + 1) > SheetGeometry.MaxRows
            || ReadLiveOrderedCriterion(call, 1) is not { } criterion)
        { return null; }

        var qualified = range.Contains('!') || criterion.Reference.Contains('!');
        var binding = 0;
        Func<string>? allocateName = qualified && call.Name != "COUNTIF" ? () => "_xlpm.g" + Dimension(++binding) : null;
        var scope = new LetScope("_xlpm.c.", nested: false, allocateName);
        var mask = BindOrderedCriteriaMatch(scope, range, criterion.Comparison, criterion.Input, separateValues: false);
        var reduction = $"SUMPRODUCT({mask})";
        if (call.Name != "COUNTIF")
        {
            var matches = scope.Bind("matches", mask);
            const string data = "_xlpm.c.samples";
            BindSelectedCriteriaArea(scope, range, data, indices => $"INDEX({matches},{indices})", bindCoordinates: false);
            reduction = CompensatedNumericReduction(data, "_xlpm.a", average: call.Name == "AVERAGEIF");
        }
        var excelReduction = scope.Finish(reduction, logical: false, out _);
        var dimensionBound = $"ROWS({range})*COLUMNS({range})<={Dimension(SheetGeometry.MaxRows)}";
        var excel = $$"""IF({{dimensionBound}},{{excelReduction}},VALUE("range size"))""";
        var native = NativeCall(call.Name, [range, criterion.Text]);
        var rangeReference = $"ISREF({range})";
        // Keep a deleted COUNTIF range from reopening in Calc as an unknown function.
        var result = call.Name == "COUNTIF"
            ? GuardCriteriaReference(rangeReference, $"IF({CalcRegexAvailable},{native},{excel})")
            : $"IF({CalcRegexAvailable},{native},{GuardCriteriaReference(rangeReference, excel)})";
        var input = criterion.Input;
        var expression = GuardCriteriaReference($"ISREF({criterion.Reference})", $"IF(ISERROR({input}),{input},{result})");
        if (qualified && expression.Length > MaxFormulaLength - CriteriaExcelSaveLengthAllowance) { return null; }
        return FinishLiveOrderedReduction(call.Name, expression, singlePair: false);
    }

    private string? TryCompileLiveNumericEquality(MappedCall call, string range, FormulaArea bounds)
    {
        if (call.Name != "COUNTIF" || !IsCalcWorksheetFormula()
            || DirectCriteriaArea(call.Arguments[0]) is null)
        { return null; }
        if (!IsForwardCriteriaArea(bounds)) { return null; }

        var live = ReadBareNumericCriterion(call, 1, allowQualified: true);
        var input = live?.Input ?? ReadExplicitNumericCriterion(call);
        if (input is null || live is null
            && (long)(bounds.Last.Row - bounds.First.Row + 1) * (bounds.Last.Column - bounds.First.Column + 1) > SheetGeometry.MaxRows)
        { return null; }

        // A numeric criterion ignores text. Concatenating an equals sign
        // makes Calc match the number's rendered spelling too.
        var native = NativeCall(call.Name, [range, input]);
        var references = $"ISREF({range})";
        var calc = $"IF(ISERROR({input}),{input},{GuardCriteriaReference(references, native)})";

        var scope = new LetScope("_xlpm.numeric.", nested: false);
        var number = scope.Bind("raw", input);
        var mapped = MapCriteriaAreaCount(range, bounds, indices =>
        {
            var position = $"INDEX({range},{indices})";
            var entry = new LetScope(scope.Prefix, nested: false);
            var sample = entry.Bind("value", position);
            var match = entry.Finish(BareNumericCriteriaMatch(sample, number), logical: false, out _);
            return SkipBlankCriteriaCell(position, match);
        });
        var excel = scope.Finish($"IF(ISERROR({number}),{number},{GuardCriteriaReference(references, mapped)})", logical: false, out _);
        var result = $"IF({CalcRegexAvailable},{calc},{excel})";
        var expression = live is { } criterion
            ? GuardCriteriaReference($"ISREF({criterion.Reference})", result)
            : GuardCriteriaReference(references, $"IF(ROWS({range})*COLUMNS({range})<={Dimension(SheetGeometry.MaxRows)},{result},#VALUE!)");
        if (expression.Length > MaxFormulaLength || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        if (live is null)
        {
            context.Unsupported("The XLSX COUNTIF retains its explicit localized numeric equality criterion. An area with more than 1,048,576 positions after an edit returns #VALUE!.");
        }
        return expression;
    }

    private string? TryCompileImplicitNumericEqualityReduction(MappedCall call, string range, FormulaArea bounds)
    {
        if (call.Name is not ("SUMIF" or "AVERAGEIF") || call.Arguments.Count != 2 || !IsCalcWorksheetFormula()
            || !IsForwardCriteriaArea(bounds)
            || (long)(bounds.Last.Row - bounds.First.Row + 1) * (bounds.Last.Column - bounds.First.Column + 1) > SheetGeometry.MaxRows)
        { return null; }

        var literal = ReadExplicitNumericCriterion(call);
        var live = IsDirectLocalCriteriaArea(call.Arguments[0]) ? ReadBareNumericCriterion(call, 1, allowQualified: true) : null;
        var input = live?.Input ?? literal;
        if (input is null || literal is not null
            && (DirectCriteriaArea(call.Arguments[0]) is not { } area || !SameWorksheet(area)))
        { return null; }

        var scope = new LetScope("_xlpm.numeric.", nested: false);
        const string selected = "_xlpm.val";
        BindSelectedCriteriaArea(scope, range, selected, BindBareNumericSelection(scope, range, input), bindCoordinates: true);
        var reduced = CompensatedNumericReduction(selected, "_xlpm.a", average: call.Name == "AVERAGEIF", columnVector: true);
        var withinSheetBound = $"ROWS({range})*COLUMNS({range})<={Dimension(SheetGeometry.MaxRows)}";
        var folded = scope.Finish(reduced, logical: false, out _);
        var excel = $"IF({withinSheetBound},{folded},#VALUE!)";
        var native = NativeCall(call.Name, [range, input]);
        var result = $"IF({CalcRegexAvailable},{native},{GuardCriteriaReference($"ISREF({range})", excel)})";
        var expression = live is { } criterion
            ? GuardCriteriaReference($"ISREF({criterion.Reference})", $"IF(ISERROR({input}),{input},{result})") : result;
        if (expression.Length > MaxFormulaLength - CriteriaExcelSaveLengthAllowance || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        var equality = literal is null ? "numeric equality" : "explicit localized numeric equality";
        context.Unsupported($"The XLSX {call.Name} retains its live {equality} criterion. Excel can retain #REF! after a deleted range where Calc reopens with Err:504. An area with more than 1,048,576 positions after an edit returns #VALUE!.");
        return expression;
    }

    private string? ReadExplicitNumericCriterion(MappedCall call)
        => call.ExplicitDecimalCriterion is not null
            && ReadOrderedCriteriaLiteral(call, call.Arguments[1], allowQuoted: true) is { ExplicitDecimal: true } literal
            ? literal.Number : null;

    private static Func<string, string> BindBareNumericSelection(LetScope scope, string range, string input)
    {
        var number = scope.Bind("raw", input);
        const string sample = "_xlpm.numeric.value";
        const string threshold = "_xlpm.numeric.limit";
        var match = scope.Bind("match", FutureCall("LAMBDA", [sample, threshold, BareNumericCriteriaMatch(sample, threshold)]));
        return indices =>
        {
            var position = $"INDEX({range},{indices})";
            return SkipBlankCriteriaCell(position, $"{match}({position},{number})");
        };
    }

    private static bool IsForwardCriteriaArea(FormulaArea area)
        => area.First.Row <= area.Last.Row && area.First.Column <= area.Last.Column
            && (area.First.Row != area.Last.Row || area.First.Column != area.Last.Column);

    private static string MapCriteriaAreaCount(string range, FormulaArea? authoredBounds, Func<string, string> match)
    {
        const string row = "_xlpm.numeric.row";
        const string column = "_xlpm.numeric.column";
        // An initially unequal shape can be repaired on either axis.
        var horizontal = authoredBounds is { } bounds && bounds.First.Row == bounds.Last.Row;
        var rectangle = !horizontal && (authoredBounds is not { } area || area.First.Column != area.Last.Column);
        var indices = horizontal ? $"1,{row}" : $"{row},{(rectangle ? column : "1")}";
        var mapped = Count(row, horizontal ? "COLUMNS" : "ROWS", match(indices));
        // Each column produces a scalar count. Neither MAP needs a vector as long as the area.
        return rectangle ? Count(column, "COLUMNS", mapped) : mapped;

        string Count(string index, string dimension, string body)
        {
            var point = FutureCall("LAMBDA", [index, body]);
            return $"SUM(_xlfn.MAP(_xlfn.SEQUENCE({dimension}({range})),{point}))";
        }
    }

    // Query the live reference before reading the value, which would materialize an absent cell as zero.
    private static string SkipBlankCriteriaCell(string position, string value)
        => $"IF(ISBLANK({position}),0,{value})";

    private string? TryCompileCertifiedTextNumericCountIf(MappedCall call, string range, FormulaArea bounds)
    {
        if (call.Name != "COUNTIF" || !IsCalcWorksheetFormula()
            || !IsDirectLocalCriteriaArea(call.Arguments[0]) || !IsForwardCriteriaArea(bounds))
        { return null; }

        var (start, end) = Unwrap(call.Arguments[1]);
        if (end != start + 3 || tokens[start].Text != "\"=\"" || tokens[start + 1].Text != "&"
            || ReadNumericCriterion(call, start + 2, end, allowQualified: false) is not { } criterion)
        { return null; }

        const string raw = "_xlpm.numeric.raw";
        var scope = new LetScope("_xlpm.cert.", nested: false);
        scope.BindName(raw, criterion.Input);
        var magnitude = scope.Bind("mag", $"ABS({raw})");
        var scale = scope.Bind("scale", $"IF({magnitude}<1E-280,POWER(2,128),1)");
        // Excel's native comparison can merge the last two integers below
        // 2^53 or lose a tiny residual. Certify the domain before counting.
        var under = scope.Bind("under", $"{Compare(magnitude, "POWER(2,53)")}<0");
        var bounded = scope.Bind("ib", $"IF({under},{magnitude},0)");
        var floor = BindExactFloor(scope, "i.", bounded);
        var integral = scope.Bind("integer", $"AND({under},{ReparsesExactly(magnitude, floor)})");
        var small = scope.Bind("small", $"{Compare(magnitude, "1E12")}<0");
        var units = scope.Bind("units", $"IF({small},ROUND({raw}*100,0),0)");
        var cents = scope.Bind("cent", $"AND({small},{ReparsesExactly(raw, $"({units}/100)")})");
        var kind = scope.Bind("kind", $"IF({integral},1,IF({cents},2,0))");
        var integerMagnitude = scope.Bind("im", $"IF({integral},{magnitude},0)");
        var (leading, tail) = BindIntegerTextChunks(scope, "", "q", integerMagnitude, pointwise: false);
        var major = scope.Bind("whole", $"QUOTIENT(ABS({units}),100)");
        var minor = scope.Bind("minor", $"STANDARDIZE(ABS({units}),{major}*100,1)");
        var integers = $$"""IF({{leading}}>0,TEXT({{leading}},"0")&TEXT({{tail}},"00000000"),TEXT({{integerMagnitude}},"0"))""";
        var fractions = $$"""TEXT({{major}},"0")&MID(1.5&"",2,1)&LEFT(TEXT({{minor}},"00"),IF(MOD({{minor}},10)=0,1,2))""";
        var spelling = new LetScope(scope.Prefix, nested: false);
        var text = spelling.Bind("text", $$"""IF({{raw}}<0,"-","")&IF({{kind}}=1,{{integers}},{{fractions}})""");

        var mapped = MapCriteriaAreaCount(range, bounds, indices =>
        {
            var position = $"INDEX({range},{indices})";
            var entry = new LetScope("_xlpm.numeric.", nested: false);
            var sample = entry.Bind("value", position);
            var fromText = $"IF(ISTEXT({sample}),--EXACT({sample},{text}),0)";
            var match = entry.Finish(TypedNumericCriteriaMatch(sample, raw, fromText), logical: false, out _);
            return SkipBlankCriteriaCell(position, match);
        });
        var count = spelling.Finish(mapped, logical: false, out _);
        var native = NativeCall(call.Name, [range, "\"=\"" + "&" + criterion.Input]);
        var result = scope.Finish($"IF({kind}=0,NA(),IF({CalcRegexAvailable},{native},{count}))", logical: false, out _);
        var guardedRange = GuardCriteriaReference($"ISREF({range})", result);
        var expression = GuardCriteriaReference($"ISREF({criterion.Reference})",
            $"IF(ISERROR({criterion.Input}),{criterion.Input},{guardedRange})");
        if (expression.Length > MaxFormulaLength || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        context.Unsupported("The XLSX COUNTIF keeps an explicitly concatenated numeric criterion live for exact integers with magnitude below 2^53 and round-tripping cents with magnitude below 10^12. Other live thresholds return #N/A.");
        return expression;

        string ReparsesExactly(string source, string candidate) => $"{Compare($"{source}*{scale}", $"{candidate}*{scale}")}=0";
    }

    private (string Input, string Reference)? ReadBareNumericCriterion(MappedCall call, int index, bool allowQualified)
    {
        var (start, end) = Unwrap(call.Arguments[index]);
        return ReadNumericCriterion(call, start, end, allowQualified);
    }

    private (string Input, string Reference)? ReadNumericCriterion(MappedCall call, int start, int end, bool allowQualified)
    {
        if (end != start + 1) { return null; }
        var site = call.LiveNumericCriterion?.Opening == start ? call.LiveNumericCriterion : call.EarlierLiveNumericCriterion;
        return site is { } criterion && criterion.Opening == start && (allowQualified || !criterion.Reference.Contains('!'))
            ? (tokens[start].Text, criterion.Reference) : null;
    }

    private static string BareNumericCriteriaMatch(string sample, string number)
        => TypedNumericCriteriaMatch(sample, number, "0");

    private static string TypedNumericCriteriaMatch(string sample, string number, string fallback)
    {
        var comparison = new LetScope("_xlpm.numeric.pair.", nested: false);
        var (available, difference) = BindComparisonDifference(comparison, $"{sample}*1", number,
            unscaledComparison: false, out var sign);
        var numeric = comparison.Finish($"--IF({available},{difference}=0,{sign}=SIGN({number}))", logical: false, out _);
        return $"IF(OR(ISNUMBER({sample}),ISLOGICAL({sample})),{numeric},{fallback})";
    }

    private string? TryCompilePairedBareNumericCriteria(MappedCall call, int offset, string basis)
    {
        var count = offset == 0;
        if (call.Name is not ("COUNTIFS" or "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs)
            || call.Arguments.Count != offset + 4 || !IsCalcWorksheetFormula())
        { return null; }

        var firstArea = call.Arguments[offset];
        var secondArea = call.Arguments[offset + 2];
        var columns = IsLocalCriteriaVector(firstArea, out var height)
            && IsLocalCriteriaVector(secondArea, out var secondHeight) && secondHeight == height;
        var bounds = columns ? null : AlignedCriteriaArea(firstArea, secondArea, allowQualified: count);
        var qualifiedValues = call.Name is ("SUMIFS" or "AVERAGEIFS")
            && IsDirectLocalCriteriaArea(firstArea) && IsDirectLocalCriteriaArea(secondArea)
            && DirectCriteriaArea(call.Arguments[0]) is { First.Sheet: { } valueSheet }
            && !string.Equals(valueSheet, context.Sheet, StringComparison.OrdinalIgnoreCase);
        if (!columns && bounds is null
            || !count && !HasPairedValueArea()
            || ReadBareNumericCriterion(call, offset + 1, allowQualified: true) is not { } first
            || ReadBareNumericCriterion(call, offset + 3, allowQualified: true) is not { } second)
        { return null; }

        var range = count ? basis : TokenText(firstArea);
        var other = TokenText(call.Arguments[offset + 2]);
        var scope = new LetScope("_xlpm.numeric.", nested: false);
        var firstNumber = scope.Bind("first", first.Input);
        var secondNumber = scope.Bind("second", second.Input);
        const string row = "_xlpm.numeric.row";
        const string sample = "_xlpm.numeric.value";
        const string threshold = "_xlpm.numeric.raw";
        var match = scope.Bind("match", FutureCall("LAMBDA", [sample, threshold, BareNumericCriteriaMatch(sample, threshold)]));
        var valueReference = $"ISREF({basis})";
        var size = $"ROWS({range})=ROWS({other})";
        var calcReferences = $"ISREF({first.Reference}),ISREF({second.Reference})";
        string result;
        if (bounds is { } area)
        {
            size = $"AND({size},COLUMNS({range})=COLUMNS({other}))";
            if (count) { result = MapCriteriaAreaCount(range, area, PairAt); }
            else
            {
                size = $"AND({size},ROWS({basis})=ROWS({range}),COLUMNS({basis})=COLUMNS({range}),ROWS({basis})*COLUMNS({basis})<={Dimension(SheetGeometry.MaxRows)})";
                result = ReduceArea();
            }
        }
        else
        {
            var point = FutureCall("LAMBDA", [row, PairAt(row + ",1")]);
            var mapped = $"_xlfn.MAP(_xlfn.SEQUENCE(ROWS({range})),{point})";
            if (count) { result = $"SUM({mapped})"; }
            else
            {
                var mask = scope.Bind("selected", mapped);
                result = "_xlfn.LET(" + CompileCriteriaGroupReduction(call.Name, mask, basis, "_xlpm.val") + ")";
                size = $"AND({size},ROWS({basis})=ROWS({range}))";
            }
        }
        if (!count) { calcReferences += "," + valueReference; }
        var nativeName = NativeCriteriaName(call.Name);
        var native = NativeCall(nativeName, count
            ? [range, first.Input, other, second.Input]
            : [basis, range, first.Input, other, second.Input]);
        var rendered = scope.Finish(result, logical: false, out _);
        var sized = $$"""IF({{size}},{{rendered}},VALUE("range size"))""";
        if (!count) { sized = GuardCriteriaReference(valueReference, sized); }
        var excel = GuardLiveNumericCriterion(second.Input, second.Reference, other,
            GuardLiveNumericCriterion(first.Input, first.Reference, range, sized));
        // A missing operand can lose the native call on Calc reopen.
        var calc = $"IFERROR(AND({CalcRegexAvailable},{calcReferences}),FALSE())";
        var expression = $"IF({calc},{native},{excel})";
        var qualifiedThreshold = first.Reference.Contains('!') || second.Reference.Contains('!');
        var lengthLimit = qualifiedValues || qualifiedThreshold
            ? MaxFormulaLength - CriteriaExcelSaveLengthAllowance : MaxFormulaLength;
        if (expression.Length > lengthLimit || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        var limit = !count && bounds is not null
            ? " A matching area with more than 1,048,576 positions after an edit also returns #VALUE!." : "";
        var name = call.Name is MinIfs or MaxIfs ? nativeName[6..] : nativeName;
        context.Unsupported($"The XLSX {name} retains two live numeric equality criteria. Deleted criteria can retain #REF! where Calc reopens with Err:504. Excel uses #VALUE! for unequal ranges where Calc reports Err:502.{limit}");
        return expression;

        bool HasPairedValueArea()
        {
            if (columns && !qualifiedValues)
            { return IsLocalCriteriaVector(call.Arguments[0], out var valueHeight) && valueHeight == height; }
            return IsBoundedAlignedCriteriaArea(firstArea, call.Arguments[0], allowQualified: qualifiedValues);
        }

        string ReduceArea()
        {
            const string data = "_xlpm.val";
            BindSelectedCriteriaArea(scope, basis, data, PairAt, bindCoordinates: false);
            return CompileSelectedCriteriaAreaReduction(call.Name, data, compactVector: false);
        }

        string PairAt(string indices)
            => $"IF({Match(range, firstNumber, indices)},{Match(other, secondNumber, indices)},0)";

        string Match(string area, string number, string indices)
        {
            var position = $"INDEX({area},{indices})";
            return SkipBlankCriteriaCell(position, $"{match}({position},{number})");
        }
    }

    private FormulaArea? AlignedCriteriaArea((int Start, int End) first, (int Start, int End) second)
        => AlignedCriteriaArea(first, second, allowQualified: false);

    private FormulaArea? AlignedCriteriaArea((int Start, int End) first, (int Start, int End) second, bool allowQualified)
    {
        if (ForwardArea(first) is not { } left || ForwardArea(second) is not { } right) { return null; }
        return SameCriteriaAreaExtents(left, right) ? left : null;

        FormulaArea? ForwardArea((int Start, int End) argument)
            => DirectCriteriaArea(argument) is { } area && IsForwardCriteriaArea(area)
                && (allowQualified ? SameWorksheet(area) : area is { First.Sheet: null, Last.Sheet: null }) ? area : null;
    }

    private static bool SameCriteriaAreaExtents(FormulaArea left, FormulaArea right)
        => left.Last.Row - left.First.Row == right.Last.Row - right.First.Row
            && left.Last.Column - left.First.Column == right.Last.Column - right.First.Column;

    private static bool IsWithinCriteriaAreaLimit(FormulaArea area)
        => (long)(area.Last.Row - area.First.Row + 1) * (area.Last.Column - area.First.Column + 1) <= SheetGeometry.MaxRows;

    private bool IsBoundedAlignedCriteriaArea((int Start, int End) first, (int Start, int End) second, bool allowQualified)
        => AlignedCriteriaArea(first, second, allowQualified) is { } area && IsWithinCriteriaAreaLimit(area);

    private string? TryCompileMixedLiveNumericCriteria(MappedCall call, int offset, string basis)
    {
        if (!IsMultipleCriteria(call.Name) || call.Arguments.Count != offset + 4 || !IsCalcWorksheetFormula())
        { return null; }

        var count = offset == 0;
        var firstArea = call.Arguments[offset];
        var secondArea = call.Arguments[offset + 2];
        var columns = IsLocalCriteriaVector(firstArea, out var height)
            && IsLocalCriteriaVector(secondArea, out var secondHeight) && secondHeight == height
            && (count || IsLocalCriteriaVector(call.Arguments[0], out var valueHeight) && valueHeight == height);
        var bounds = columns ? null : AlignedCriteriaArea(firstArea, secondArea, allowQualified: true);
        if (!columns && (bounds is null || !count && !IsBoundedAlignedCriteriaArea(firstArea, call.Arguments[0], allowQualified: true)))
        { return null; }

        var equality = ReadBareNumericCriterion(call, offset + 1, allowQualified: true);
        var equalityFirst = equality is not null;
        equality ??= ReadBareNumericCriterion(call, offset + 3, allowQualified: true);
        if (equality is not { } exact
            || ReadLiveOrderedCriterion(call, offset + (equalityFirst ? 3 : 1)) is not { } ordered)
        { return null; }

        var firstRange = count ? basis : TokenText(call.Arguments[offset]);
        var secondRange = TokenText(call.Arguments[offset + 2]);
        var (exactRange, orderedRange) = equalityFirst ? (firstRange, secondRange) : (secondRange, firstRange);
        var qualifiedValueReduction = !count && (basis.Contains('!') || firstRange.Contains('!') || secondRange.Contains('!'));
        var compactBindings = qualifiedValueReduction && call.Name is "SUMIFS" or "AVERAGEIFS";
        var reduction = count && columns
            ? CompileMixedLiveNumericCount(exactRange, exact.Input, orderedRange, ordered)
            : CompileMixedLiveNumericReduction(call.Name, basis, exactRange, exact.Input, quoted: null, CriteriaPresence.None,
                textMatch: null, orderedRange, ordered, bounds, compactBindings, shortNames: false, initiallyUnequal: false, singleTextCell: false);
        var size = $"ROWS({firstRange})=ROWS({secondRange})";
        if (!columns)
        {
            size = count
                ? $"AND({size},COLUMNS({firstRange})=COLUMNS({secondRange}))"
                : $"AND({size},COLUMNS({firstRange})=COLUMNS({secondRange}),ROWS({basis})=ROWS({firstRange}),COLUMNS({basis})=COLUMNS({firstRange}),ROWS({basis})*COLUMNS({basis})<={Dimension(SheetGeometry.MaxRows)})";
        }
        else if (!count) { size = $"AND({size},ROWS({basis})=ROWS({firstRange}))"; }
        var sized = $$"""IF({{size}},{{reduction}},VALUE("range size"))""";
        if (!count) { sized = GuardCriteriaReference($"ISREF({basis})", sized); }
        var exactPair = (exact.Input, exact.Reference, Range: exactRange);
        var orderedPair = (ordered.Input, ordered.Reference, Range: orderedRange);
        var (first, last) = equalityFirst ? (exactPair, orderedPair) : (orderedPair, exactPair);
        var excel = GuardLiveNumericCriterion(last.Input, last.Reference, last.Range,
            GuardLiveNumericCriterion(first.Input, first.Reference, first.Range, sized));
        var firstText = equalityFirst ? exact.Input : ordered.Text;
        var lastText = equalityFirst ? ordered.Text : exact.Input;
        var nativeName = NativeCriteriaName(call.Name);
        var native = NativeCall(nativeName, count
            ? [firstRange, firstText, secondRange, lastText]
            : [basis, firstRange, firstText, secondRange, lastText]);
        var valueReference = count ? "" : $",ISREF({basis})";
        var calc = $"IFERROR(AND({CalcRegexAvailable},ISREF({first.Reference}),ISREF({last.Reference}){valueReference}),FALSE())";
        var expression = $"IF({calc},{native},{excel})";
        var qualifiedThreshold = exact.Reference.Contains('!') || ordered.Reference.Contains('!');
        var lengthLimit = qualifiedValueReduction || qualifiedThreshold
            ? MaxFormulaLength - CriteriaExcelSaveLengthAllowance : MaxFormulaLength;
        if (expression.Length > lengthLimit || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        var name = call.Name is MinIfs or MaxIfs ? nativeName[6..] : nativeName;
        var limit = columns || count ? "" : " A matching area with more than 1,048,576 positions after an edit also returns #VALUE!.";
        context.Unsupported($"The XLSX {name} retains one live numeric equality and one live ordered criterion. Deleted criteria can retain #REF! where Calc reopens with Err:504. Excel uses #VALUE! for unequal ranges where Calc reports Err:502.{limit}");
        return expression;
    }

    private static string CompileMixedLiveNumericCount(string exactRange, string equality, string orderedRange, LiveOrderedCriterion ordered)
    {
        var scope = new LetScope("_xlpm.criteria.", nested: false);
        var orderedMask = BindOrderedCriteriaMatch(scope, orderedRange, ordered.Comparison, ordered.Input, separateValues: false);
        const string row = "_xlpm.numeric.row";
        var entry = new LetScope("_xlpm.numeric.", nested: false);
        var position = $"INDEX({exactRange},{row},1)";
        var sample = entry.Bind("value", position);
        var number = scope.Bind("equals", equality);
        var typed = entry.Finish(BareNumericCriteriaMatch(sample, number), logical: false, out _);
        var point = FutureCall("LAMBDA", [row, $"IF(ISBLANK({position}),0,{typed})"]);
        var exactMask = $"_xlfn.MAP(_xlfn.SEQUENCE(ROWS({exactRange})),{point})";
        return scope.Finish($"SUMPRODUCT(({orderedMask})*({exactMask}))", logical: false, out _);
    }

    private static string CompileMixedLiveNumericReduction(string function, string values, string exactRange, string equality,
        string? quoted, CriteriaPresence presence, PartialTextMatch? textMatch, string orderedRange, LiveOrderedCriterion ordered, FormulaArea? area,
        bool compactBindings, bool shortNames, bool initiallyUnequal, bool singleTextCell)
    {
        // Keep the equality operand numeric. Only the ordered criterion passes through Calc's decimal spelling.
        var binding = 0;
        Func<string>? allocateName = compactBindings ? AllocateBinding : null;
        var scope = new LetScope("_xlpm.", nested: false, allocateName);
        var raw = scope.Bind("raw", ordered.Input);
        var rendered = scope.Bind("t.text", BindCalcNumberText(scope, "t.", raw, pointwise: false, out var integral));
        var threshold = scope.Bind("threshold", BindOrderedCriteriaThreshold(scope, raw, rendered, integral));
        var key = shortNames ? AllocateBinding() : "_xlpm.key";
        var bound = shortNames ? AllocateBinding() : "_xlpm.bound";
        var compare = new LetScope(scope.Prefix, nested: false, allocateName);
        var (available, difference) = BindComparisonDifference(compare, key, bound, unscaledComparison: false, out var sign);
        var signed = compare.Finish($"IF({available},{difference},{sign}-SIGN({bound}))", logical: false, out _);
        var compareNumbers = scope.Bind("match", FutureCall("LAMBDA", [key, bound, signed]));
        var data = shortNames ? AllocateBinding() : "_xlpm.val";
        if (area is { } bounds)
        {
            if (singleTextCell)
            {
                return scope.Finish(CompileSingleCriteriaReduction(function, values, At("1"), scope), logical: false, out _);
            }
            if (function == "COUNTIFS")
            {
                var authoredBounds = initiallyUnequal || presence != CriteriaPresence.None || textMatch is not null ? null : bounds;
                return scope.Finish(MapCriteriaAreaCount(exactRange, authoredBounds, At), logical: false, out _);
            }

            var compactVector = function is "SUMIFS" or "AVERAGEIFS";
            BindSelectedCriteriaArea(scope, values, data, At, compactVector, allocateCoordinateName: shortNames ? allocateName : null,
                alignedDimensions: null);
            var firstError = shortNames ? AllocateBinding() : "_xlpm.err";
            return scope.Finish(CompileSelectedCriteriaAreaReduction(function, data, compactVector,
                shortNames ? allocateName : null, firstError), logical: false, out _);
        }
        var mask = scope.Bind("sel", $"{Match(exactRange, equality, "=")}*{Match(orderedRange, threshold, ordered.Comparison)}");
        var result = CompileCriteriaGroupReduction(function, mask, values, data);
        return scope.Finish("_xlfn.LET(" + result + ")", logical: false, out _);

        string AllocateBinding()
            => shortNames ? CompactCriteriaBinding(binding++, extended: true) : "_xlpm.g" + Dimension(++binding);

        string At(string indices)
        {
            var exactCell = $"INDEX({exactRange},{indices})";
            var orderedCell = $"INDEX({orderedRange},{indices})";
            var exactMatch = textMatch is { } text
                ? MatchPartialText(exactCell, text)
                : MatchCriteriaPresence(exactCell, presence) ?? Match(exactCell, equality, "=");
            if (quoted is not null) { exactMatch = MatchQuotedNumericCriterion(exactCell, quoted, exactMatch); }
            var pair = $"{exactMatch}*{Match(orderedCell, threshold, ordered.Comparison)}";
            if (function == "COUNTIFS")
            {
                var guardedPair = SkipBlankCriteriaCell(orderedCell, pair);
                return presence == CriteriaPresence.Blank ? guardedPair : SkipBlankCriteriaCell(exactCell, guardedPair);
            }
            return quoted is not null ? SkipBlankCriteriaCell(exactCell, pair) : pair;
        }

        string Match(string range, string numeric, string comparison)
            => $"IF({NumericCriteriaKey(range)},--({compareNumbers}(IFERROR({range}*1,0),{numeric}){comparison}0),0)";
    }

    // A qualified bare text operand fixes the matching area at one cell.
    private static string CompileSingleCriteriaReduction(string function, string values, string match, LetScope scope)
    {
        if (function == "COUNTIFS") { return match; }
        var selected = scope.Bind("selected", SelectedCriteriaValues(match, $"INDEX({values},1)"));
        var empty = function == "AVERAGEIFS" ? "0/0" : "0";
        return $"IF(ISERROR({selected}),{selected},{AggregateNumericValues(selected, empty)})";
    }

    private static string CompileSelectedCriteriaAreaReduction(string function, string data, bool compactVector)
        => CompileSelectedCriteriaAreaReduction(function, data, compactVector, allocateName: null, "_xlpm.err");

    private static string CompileSelectedCriteriaAreaReduction(
        string function, string data, bool compactVector, Func<string>? allocateName, string firstError)
        => CompileSelectedCriteriaAreaReduction(function, data, compactVector, allocateName, firstError, sharedDifference: null);

    private static string CompileSelectedCriteriaAreaReduction(
        string function, string data, bool compactVector, Func<string>? allocateName, string firstError, string? sharedDifference)
        => function is MinIfs or MaxIfs
            ? CompileSelectedExtremum(function, data, data, "_xlpm.firsterr")
            : $"_xlfn.LET({CompileSelectedCriteriaSumOrAverage(function, data, data, columnVector: compactVector, allocateName, firstError, sharedDifference)})";

    private static void BindSelectedCriteriaArea(LetScope scope, string values, string data, Func<string, string> predicate,
        bool bindCoordinates)
        => BindSelectedCriteriaArea(scope, values, data, predicate, bindCoordinates, allocateCoordinateName: null, alignedDimensions: null);

    private static void BindSelectedCriteriaArea(LetScope scope, string values, string data, Func<string, string> predicate,
        bool bindCoordinates, Func<string>? allocateCoordinateName, (string Rows, string Columns)? alignedDimensions)
    {
        var rows = alignedDimensions?.Rows ?? scope.Bind("rows", $"ROWS({values})");
        var columns = alignedDimensions?.Columns ?? $"COLUMNS({values})";
        var total = scope.Bind("size", $"{rows}*{columns}");
        // Calc visits columns first for the first selected error and the numeric fold.
        // Keep the MAP binding with the criterion matcher so Calc can reopen its invocation.
        var sequence = $"_xlfn.SEQUENCE({total},1,0)";
        if (bindCoordinates)
        {
            BindCriteriaCoordinateMap(scope, data, rows, sequence, At, allocateCoordinateName);
        }
        else
        {
            var point = scope.Prefix + "point";
            var indices = $"MOD({point},{rows})+1,INT({point}/{rows})+1";
            var item = FutureCall("LAMBDA", [point, At(indices)]);
            scope.BindName(data, $"_xlfn.MAP({sequence},{item})");
        }

        string At(string indices) => SelectedCriteriaValues(predicate(indices), $"INDEX({values},{indices})");
    }

    private static void BindCriteriaCoordinateMap(LetScope scope, string data, string rows, string sequence,
        Func<string, string> at, Func<string>? allocateCoordinateName)
    {
        // Pass both coordinates directly to MAP. A LET inside its lambda fails Calc import.
        var points = scope.Bind("points", sequence);
        var rowNumber = allocateCoordinateName?.Invoke() ?? scope.Prefix + "prow";
        var columnNumber = allocateCoordinateName?.Invoke() ?? scope.Prefix + "pcol";
        var select = FutureCall("LAMBDA", [rowNumber, columnNumber, at($"{rowNumber},{columnNumber}")]);
        scope.BindName(data, $"_xlfn.MAP(MOD({points},{rows})+1,INT({points}/{rows})+1,{select})");
    }

    private static string GuardLiveNumericCriterion(string input, string reference, string range, string value)
        => GuardCriteriaReference($"ISREF({reference})",
            $"IF(ISERROR({input}),{input},IF(ISREF({range}),{value},{ReferenceErrorFormula}))");

    private string? TryCompileLiveOrderedImplicitReduction(MappedCall call, string range)
    {
        if (!IsCalcWorksheetFormula() || call.Arguments.Count != 2 || !IsLocalCriteriaVector(call.Arguments[0], out _)
            || ReadLiveOrderedCriterion(call, 1) is not { } criterion || criterion.Reference.Contains('!'))
        { return null; }

        var native = NativeCall(call.Name, [range, criterion.Text]);
        var excel = CompileLiveOrderedCriteriaResult(call, range, range, criterion.Comparison, criterion.Input, null);
        var rangeReference = $"ISREF({range})";
        var result = call.Name == "SUMIF"
            ? GuardCriteriaReference(rangeReference, $"IF({CalcRegexAvailable},{native},{excel})")
            : $"IF({CalcRegexAvailable},{native},{GuardCriteriaReference(rangeReference, excel)})";
        var input = criterion.Input;
        var expression = GuardCriteriaReference($"ISREF({criterion.Reference})",
            $"IF(ISERROR({input}),{input},{result})");
        return FinishLiveOrderedReduction(call.Name, expression, singlePair: false);
    }

    private string? TryCompileLiveCellCriterion(MappedCall call, string range, string values, FormulaArea bounds, FormulaArea? sumBounds)
    {
        if (call.Name is not ("COUNTIF" or "SUMIF") || namedDefinition || validationScalar || validationRange
            || InArrayCalculation() || MatchingSyntax != FormulaMatchSyntax.Wildcard || CaseSensitive == true
            || !IsDirectLocalCriteriaArea(call.Arguments[0])) { return null; }

        var criterion = Unwrap(call.Arguments[1]);
        if (!IsLiveAuthoredCell(criterion) || tokens[criterion.Start].Area is not { First.Sheet: null }) { return null; }

        var criterionReference = TokenText(criterion);
        var test = $"ISREF({criterionReference}),ISREF({range})";
        if (sumBounds is { } explicitBounds)
        {
            if (!IsDirectLocalCriteriaArea(call.Arguments[2])) { return null; }
            var (left, top, right, bottom) = CriteriaBounds(bounds);
            var (sumLeft, sumTop, sumRight, sumBottom) = CriteriaBounds(explicitBounds);
            if (right - left != sumRight - sumLeft || bottom - top != sumBottom - sumTop) { return null; }
            test += $",ISREF({values})";
        }

        var arguments = $"{range},{criterionReference}";
        var native = sumBounds is null ? $"{call.Name}({arguments})" : $"{call.Name}({arguments},{values})";
        var expression = GuardCriteriaReference($"AND({test})", native);
        CheckNesting(expression, call.Name);
        context.Unsupported(call.Name == "SUMIF"
            ? "The editable SUMIF criterion uses native match and coercion rules. A deleted input range can retain #REF! where Calc reopens the ODS with Err:504."
            : "The editable COUNTIF criterion uses native match and coercion rules, which can differ between editors.");
        return expression;
    }

    private bool IsOrderedCriterionPosition(MappedCall call) => call.Name switch
    {
        "COUNTIF" or "SUMIF" or "AVERAGEIF" => call.Arguments.Count == 1,
        "COUNTIFS" => call.Arguments.Count is 1 or 3 || calcProducer && call.Arguments.Count is 5 or 7,
        "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs => call.Arguments.Count is 2 or 4 || calcProducer && call.Arguments.Count == 6,
        _ => false
    };

    private bool IsFourthValueCriterionPosition(MappedCall call)
        => calcProducer && call is { Name: "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs, Arguments.Count: 8 };

    private readonly record struct LiveOrderedCriterion(string Comparison, string Input, string Reference, string Text);

    private LiveOrderedCriterion? ReadLiveOrderedCriterion(MappedCall call, int index)
    {
        var (start, end) = Unwrap(call.Arguments[index]);
        if (end != start + 3 || tokens[start].Text is not ("\">=\"" or "\">\"" or "\"<=\"" or "\"<\"")
            || tokens[start + 1].Text != "&")
        { return null; }
        var position = start + 2;
        var site = call.LiveNumericCriterion?.Opening == position ? call.LiveNumericCriterion : call.EarlierLiveNumericCriterion;
        if (site?.Opening != position) { site = call.FirstLiveNumericCriterion; }
        if (site is not { } live || live.Opening != position) { return null; }
        var op = tokens[start].Text;
        var input = tokens[start + 2].Text;
        return new(op[1..^1], input, live.Reference, op + "&" + input);
    }

    private string CompileLiveOrderedCriteriaResult(
        MappedCall call, string range, string values, string comparison, string input, string? fixedPredicate)
    {
        var separateAverageValues = call.Name == "AVERAGEIFS";
        var average = call.Name == "AVERAGEIF" || separateAverageValues;
        var implicitSum = call.Name == "SUMIF" && call.Arguments.Count == 2;
        var separateSum = call.Name == "SUMIFS" && call.Arguments.Count == 3;
        var separateExtremum = call.Name is MinIfs or MaxIfs && call.Arguments.Count == 3;
        var separateValues = separateAverageValues || separateSum || separateExtremum;
        var prefix = average || implicitSum || separateSum || separateExtremum ? "_xlpm.c." : "_xlpm.criteria.";
        var scope = new LetScope(CalendarPrefix(call, prefix, nested: true), nested: true);
        var mask = BindOrderedCriteriaMatch(scope, range, comparison, input, separateValues);
        if (fixedPredicate is not null) { mask = $"({mask})*({fixedPredicate})"; }
        var result = separateExtremum
            ? CompileSelectedExtremum(call.Name, values, scope.Bind("samples", SelectedCriteriaValues(mask, values)), "_xlpm.firsterr")
            : implicitSum
            // A numeric match selects the same live value. Text, blanks and cell errors never match.
            ? CompensatedNumericReduction(scope.Bind("samples", $$"""IF({{mask}},{{values}},"")"""), "_xlpm.a", average: false)
            : average || separateSum
                ? CompileLiveOrderedValueReduction(scope, mask, values, separateValues, average)
                : CompileCriteriaResult(call.Name, mask, values, nesting: 1);
        return scope.Finish(call, result);
    }

    private static string BindOrderedCriteriaMatch(LetScope scope, string range, string comparison, string input, bool separateValues)
    {
        var raw = scope.Bind("raw", input);
        var rendered = scope.Bind("t.text", BindCalcNumberText(scope, "t.", raw, pointwise: false, out var integral));

        var threshold = scope.Bind(separateValues ? "l" : "threshold", BindOrderedCriteriaThreshold(scope, raw, rendered, integral));
        var valid = scope.Bind("valid", NumericCriteriaKey(range));
        var key = scope.Bind("key", $"IF({valid},IFERROR({range}*1,0),0)");
        // The shared comparison bindings are pointwise on these numeric operands.
        var (available, difference) = BindComparisonDifference(scope, key, threshold);
        var compare = $"IF({available},{difference}{comparison}0,SIGN({key}){comparison}SIGN({threshold}))";
        return $"IF({valid},--({compare}),0)";
    }

    private static string CompileLiveOrderedValueReduction(LetScope scope, string mask, string values, bool separateValues, bool average)
    {
        // Calc counts selected logicals as 1/0, and returns the first selected
        // cell error before reducing its compensated sum.
        var data = scope.Bind(separateValues ? "sv" : "samples", SelectedCriteriaValues(mask, values));
        // With separate value cells, a matching row can contain a value error.
        var position = separateValues ? SelectedErrorPosition(data, values) : $"MATCH(1,--ISERROR({data}),0)";
        var firstError = scope.Bind(separateValues ? "err" : "error", position);
        return $"IF(ISNA({firstError}),{CompensatedNumericReduction(data, "_xlpm.a", average)},INDEX({data},{firstError},1))";
    }

    private bool VectorLength((int Start, int End) argument, out int length)
    {
        var (first, last) = Unwrap(argument);
        length = 0;
        if (last != first + 1 || tokens[first] is not
            { AuthoredReference: true, ContainsAbsentWorksheet: false, Area: { } area }
            || area.First.Shape != 0)
        { return false; }
        var (left, top, right, bottom) = CriteriaBounds(area);
        length = bottom - top + 1;
        return left == right;
    }

    private static string BindOrderedCriteriaThreshold(LetScope scope, string raw, string rendered, string integral)
    {
        // A value just below 1E308 can round into the upper decimal decade.
        var separator = scope.Bind("parse.sep", "MID(1.5&\"\",2,1)");
        var scientific = scope.Bind("parse.sci", $"IF(ABS({raw})>=1E307,TEXT({raw},\"0\"&{separator}&\"##############E+000\"),\"\")");
        var upper = scope.Bind("parse.upper", $"RIGHT({scientific},5)=\"E+308\"");
        var exact = scope.Bind("parse.exact", $"SIGN(STANDARDIZE(ABS({raw}),{CalcRoundTripMagnitude(LargestNumberTexts.Length)},1))>=0");
        var mantissa = scope.Bind("parse.m", $"IF({upper},LEFT({scientific},LEN({scientific})-5),\"\")");
        var digits = scope.Bind("parse.d", $"SUBSTITUTE(SUBSTITUTE({mantissa},{separator},\"\"),\"-\",\"\")");

        // VALUE rejects exponent +308 in Excel. The at-most-15-digit mantissa
        // times five remains an exact integer. Parsing at exponent +307 and
        // doubling then rounds exactly as parsing the original decimal.
        var halfDigits = scope.Bind("parse.h", $"IF(AND({upper},NOT({exact})),TEXT(5*VALUE({digits}),\"0\"),\"\")");
        var half = $"IF({raw}<0,\"-\",\"\")&LEFT({halfDigits})&IF(LEN({halfDigits})>1,{separator}&MID({halfDigits},2,15),\"\")&\"E+307\"";

        // The largest doubles round-trip exactly through their dedicated text.
        // The lower path retains the existing formatted and exact-integer rules.
        return $"IF({integral},{raw},IF({upper},IF({exact},{raw},2*VALUE({half})),VALUE({rendered})))";
    }

    private string? TryCompileSingleOrderedCriteria(MappedCall call, string values)
    {
        if (call.Name is not ("SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs) || call.Arguments.Count != 3 || !IsCalcWorksheetFormula()
            || !IsLocalCriteriaVector(call.Arguments[0], out var valueHeight)
            || !IsLocalCriteriaVector(call.Arguments[1], out var criteriaHeight) || criteriaHeight != valueHeight
            || ReadLiveOrderedCriterion(call, 2) is not { } criterion || criterion.Reference.Contains('!'))
        { return null; }

        var range = TokenText(call.Arguments[1]);
        var nativeName = NativeCriteriaName(call.Name);
        var native = NativeCall(nativeName, [values, range, criterion.Text]);
        var excel = CompileLiveOrderedCriteriaResult(call, range, values, criterion.Comparison, criterion.Input, null);
        excel = $$"""IF(ROWS({{values}})=ROWS({{range}}),{{excel}},VALUE("range size"))""";
        var results = GuardCriteriaReference($"AND(ISREF({values}),ISREF({range}))",
            $"IF({CalcRegexAvailable},{native},{excel})");
        var input = criterion.Input;
        var expression = GuardCriteriaReference($"ISREF({criterion.Reference})", $"IF(ISERROR({input}),{input},{results})");
        var name = call.Name is MinIfs or MaxIfs ? nativeName[6..] : nativeName;
        return FinishLiveOrderedReduction(name, expression, singlePair: true);
    }

    private const string PartialTextMarker = "\"x\"";

    [Flags]
    private enum PartialTextAnchor { None = 0, Start = 1, End = 2, Both = Start | End }

    private readonly record struct PartialTextMatch(string Needle, PartialTextAnchor Anchor);
    private readonly record struct PartialTextCriterion(string Reference, FormulaArea Bounds, PartialTextMatch Match, bool BareCell);
    private readonly record struct OrderedPartialTextCriterion(PartialTextCriterion Text,
        LiveOrderedCriterion Ordered, bool OrderedFirst, string? SingletonOrderedRange);

    private bool IsTypedPartialTextWorksheetFormula()
        => calcProducer && !namedDefinition && !validationScalar && !validationRange
            && authoredMatrix is { Rows: 1, Columns: 1 }
            && MatchingSyntax is FormulaMatchSyntax.RegularExpression or FormulaMatchSyntax.Wildcard;

    private string? TryCompilePartialTextCriteria(MappedCall call, int offset)
    {
        if (!IsTypedPartialTextWorksheetFormula()) { return null; }
        if (call.Arguments.Count == offset + 2) { return TryCompileSinglePartialTextCriterion(call, offset); }
        if (call.Arguments.Count == offset + 6)
        {
            return TryCompileThreeCriteriaWithOrderedThresholds(call, offset,
                offset == 0 ? "" : TokenText(call.Arguments[0]), partialTextOnly: true);
        }
        if (call.Arguments.Count != offset + 4) { return null; }

        var live = ReadLiveOrderedCriterion(call, offset + 1);
        var orderedFirst = live is not null;
        live ??= ReadLiveOrderedCriterion(call, offset + 3);
        if (live is not { } ordered) { return null; }

        var index = orderedFirst ? offset + 2 : offset;
        var orderedArgument = call.Arguments[orderedFirst ? offset : offset + 2];
        if (ReadPartialTextProjection(call.Arguments[index], call.Arguments[index + 1]) is not { } text
            || BoundedPartialTextCompanionArea(orderedArgument, text) is not { } orderedArea)
        { return null; }

        var values = "";
        if (offset != 0)
        {
            if (BoundedPartialTextCompanionArea(call.Arguments[0], text) is not { } valueArea) { return null; }
            values = PartialTextCompanionRange(call.Arguments[0], valueArea);
        }
        var singletonOrderedRange = IsSingleCell(text.Bounds) && IsSingleCell(orderedArea)
            ? PartialTextCompanionRange(orderedArgument, orderedArea) : null;
        return TryCompileCombinedOrderedCriteria(call, offset, values,
            new(text, ordered, orderedFirst, singletonOrderedRange));
    }

    private string? TryCompileSinglePartialTextCriterion(MappedCall call, int offset)
    {
        if (ReadPartialTextProjection(call.Arguments[offset], call.Arguments[offset + 1]) is not { } text)
        { return null; }

        var range = text.Reference;
        var markers = CalcPartialTextMarkerArea(text,
            $$"""IF({{MatchPartialTextValue($"T({range})", text.Match)}},{{PartialTextMarker}},"")""");
        var nativeName = NativeCriteriaName(call.Name);
        var geometry = new LetScope("_xlpm.", nested: false);
        var rows = geometry.Bind("rows", $"ROWS({range})");
        var columns = geometry.Bind("columns", $"COLUMNS({range})");
        var conditions = $"{rows}*{columns}<={Dimension(SheetGeometry.MaxRows)}";
        string native;
        string excel;
        string? valueReference = null;
        if (offset == 0)
        {
            native = NativeCall(nativeName, [markers, PartialTextMarker]);
            excel = text.BareCell ? At("1") : CompileCount();
        }
        else
        {
            var valueArgument = call.Arguments[0];
            if (BoundedPartialTextCompanionArea(valueArgument, text) is not { } valueArea)
            { return null; }
            var values = PartialTextCompanionRange(valueArgument, valueArea);
            conditions += $",ROWS({values})={rows},COLUMNS({values})={columns}";
            native = NativeCall(nativeName, [values, markers, PartialTextMarker]);
            var selection = new LetScope("_xlpm.", nested: false);
            if (text.BareCell)
            {
                excel = CompileSingleCriteriaReduction(call.Name, values, At("1"), selection);
            }
            else
            {
                const string samples = "_xlpm.samples";
                var numericFold = call.Name is "SUMIFS" or "AVERAGEIFS";
                BindSelectedCriteriaArea(selection, values, samples, At, numericFold,
                    allocateCoordinateName: null, alignedDimensions: (rows, columns));
                excel = CompileSelectedCriteriaAreaReduction(call.Name, samples, numericFold);
            }
            excel = selection.Finish(excel, logical: false, out _);
            valueReference = $"ISREF({values})";
        }

        var result = $"IF({CalcRegexAvailable},{native},{excel})";
        result = geometry.Finish($$"""IF(AND({{conditions}}),{{result}},VALUE("range size"))""", logical: false, out _);
        // A nontext bare projection precedes the deleted-value and extent checks.
        if (valueReference is not null) { result = GuardCriteriaReference(valueReference, result); }
        if (text.BareCell)
        {
            result = GuardBareTextProjection(range, result, BareTextProjectionError(range, BareTextExcelError, []));
        }
        var lostText = BareTextProjectionError(range, ReferenceErrorFormula, []);
        result = $"IF(ISREF({range}),{result},{lostText})";
        if (result.Length > MaxFormulaLength - CriteriaExcelSaveLengthAllowance || !FitsNesting(result)) { return null; }

        arrayFormula = true;
        var name = call.Name is MinIfs or MaxIfs ? nativeName[6..] : nativeName;
        context.Unsupported($"The XLSX {name} retains a case-sensitive partial text criterion. Excel uses #REF! for a deleted criteria range where Calc reports Err:504.");
        return result;

        string CompileCount()
        {
            var scope = new LetScope("_xlpm.", nested: false);
            const string flags = "_xlpm.matches";
            BindCriteriaCoordinateMap(scope, flags, rows, $"_xlfn.SEQUENCE({rows}*{columns},1,0)", At,
                allocateCoordinateName: null);
            return scope.Finish($"SUM({flags})", logical: false, out _);
        }

        string At(string indices) => $"--{MatchPartialTextValue($"T(INDEX({range},{indices}))", text.Match)}";
    }

    private PartialTextCriterion? ReadPartialTextProjection((int Start, int End) area, (int Start, int End) key)
    {
        var (start, end) = Unwrap(area);
        var (keyStart, keyEnd) = Unwrap(key);
        if (end != start + 9 || tokens[start].Text != "IF(" || tokens[start + 1].Text != "ISTEXT("
            || tokens[start + 3].Text != ")" || tokens[start + 4].Text != "," || tokens[start + 6].Text != ","
            || tokens[start + 7].Text != "\"\"" || tokens[start + 8].Text != ")"
            || PartialTextProjectionArea(start + 2) is not { } range
            || PartialTextProjectionArea(start + 5) is null
            || tokens[start + 2].ExplicitRange != tokens[start + 5].ExplicitRange
            || tokens[start + 2].Text != tokens[start + 5].Text
            || keyEnd != keyStart + 1)
        { return null; }

        var bareCell = IsSingleCell(range) && !tokens[start + 2].ExplicitRange;
        var sourceReference = tokens[start + 2].Text;
        var reference = bareCell ? sourceReference : PartialTextRange(sourceReference, range);
        var pattern = tokens[keyStart].Text.AsSpan();
        if (pattern.Length < 2 || pattern[0] != '"' || pattern[^1] != '"') { return null; }

        var body = pattern[1..^1];
        if (MatchingSyntax == FormulaMatchSyntax.Wildcard)
        {
            if (body.Length < 2 || body[0] != '*' || body[^1] != '*') { return null; }
            body = body[1..^1];
            // FIND treats decoded wildcard escapes as literal characters. Keep the
            // existing case-invariant, digit-bearing substring and decoded length bounds.
            Span<char> literal = stackalloc char[32];
            if (body.IsEmpty || body.Length > 2 * literal.Length || !body.ContainsAnyInRange('0', '9')) { return null; }
            var length = 0;
            for (var index = 0; index < body.Length; index++)
            {
                if (length == literal.Length) { return null; }
                var character = body[index];
                if (character == '~')
                {
                    if (!TryReadWildcardEscape(body, ref index, out character)) { return null; }
                }
                else if (!char.IsAsciiDigit(character) && character is not (' ' or '-' or '_'))
                { return null; }
                literal[length++] = character;
            }
            return new(reference, range, new(string.Concat("\"", literal[..length], "\""), PartialTextAnchor.None), bareCell);
        }

        var outer = ReadPartialTextAnchors(ref body);
        if (!body.StartsWith("(?-i:", StringComparison.Ordinal) || body[^1] != ')') { return null; }
        body = body[5..^1];
        var inner = ReadPartialTextAnchors(ref body);
        if ((outer & inner) != 0 || body.Length is 0 or > 32) { return null; }
        foreach (var character in body)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not (' ' or '-' or '_'))
            { return null; }
        }
        return new(reference, range, new(string.Concat("\"", body, "\""), outer | inner), bareCell);
    }

    private static PartialTextAnchor ReadPartialTextAnchors(ref ReadOnlySpan<char> body)
    {
        var anchor = PartialTextAnchor.None;
        if (!body.IsEmpty && body[0] == '^')
        {
            anchor = PartialTextAnchor.Start;
            body = body[1..];
        }
        else if (body.StartsWith(@"\A", StringComparison.Ordinal))
        {
            anchor = PartialTextAnchor.Start;
            body = body[2..];
        }

        // Unlike $, \z requires the actual end even before a final line break.
        if (body.EndsWith(@"\z", StringComparison.Ordinal))
        {
            anchor |= PartialTextAnchor.End;
            body = body[..^2];
        }
        return anchor;
    }

    private string? TryCompileCombinedOrderedCriteria(MappedCall call, int first, string values,
        OrderedPartialTextCriterion? orderedText)
    {
        var typedText = orderedText?.Text;
        if (namedDefinition || validationScalar || validationRange || (typedText is null && InArrayCalculation())
            || call.Name is not ("COUNTIFS" or "SUMIFS" or MinIfs or MaxIfs or "AVERAGEIFS") || call.Arguments.Count != first + 4
            || call.LiveNumericCriterion is null || call.Name == "AVERAGEIFS" && !calcProducer)
        { return null; }

        var live = orderedText?.Ordered ?? ReadLiveOrderedCriterion(call, first + 1);
        var liveFirst = orderedText?.OrderedFirst ?? (live is not null);
        live ??= ReadLiveOrderedCriterion(call, first + 3);
        if (live is not { } criterion) { return null; }
        var firstThresholdQualified = criterion.Reference.Contains('!');

        var columns = IsLocalCriteriaVector(call.Arguments[first], out var height)
            && IsLocalCriteriaVector(call.Arguments[first + 2], out var secondHeight) && secondHeight == height
            && (first == 0 || IsLocalCriteriaVector(call.Arguments[0], out var valueHeight) && valueHeight == height);
        if (!PartialCellMatching && calcProducer && liveFirst && ReadLiveOrderedCriterion(call, first + 3) is { } second)
        {
            if (firstThresholdQualified || second.Reference.Contains('!'))
            {
                // Both thresholds use the bounded direct-area carrier. Existing
                // singleton and ordered-plus-literal profiles retain their scope.
                var qualifiedArea = IsCalcWorksheetFormula()
                    ? AlignedOrderedCriteriaArea(call, first, allowQualified: true) : null;
                // Compact the summing carrier to leave room for qualified addresses after edits.
                return qualifiedArea is { } qualifiedBounds
                    ? TryCompileLiveOrderedCriteriaGroup(call, first, values, criterion, second, null, qualifiedBounds,
                        bindAreaCoordinates: call.Name is "SUMIFS" or "AVERAGEIFS")
                    : null;
            }

            // The column reduction already handles a live collapse to one row.
            var qualifiedSingleton = call.Name is "COUNTIFS" or MinIfs or MaxIfs;
            var singleton = !columns && IsCalcWorksheetFormula()
                && IsExplicitRelativeSingleton(call.Arguments[first], qualifiedSingleton)
                && IsExplicitRelativeSingleton(call.Arguments[first + 2], qualifiedSingleton)
                && (first == 0 || IsExplicitRelativeSingleton(call.Arguments[0], qualifiedSingleton));
            var area = columns || singleton ? null : AlignedOrderedCriteriaArea(call, first, allowQualified: first != 0);
            if (columns || singleton || area is not null)
            {
                return TryCompileLiveOrderedCriteriaGroup(call, first, values, criterion, second, null, area, bindAreaCoordinates: false);
            }
        }
        var literal = call.Arguments[liveFirst ? first + 3 : first + 1];
        var literalCriterion = typedText is null ? ReadOrderedCriteriaLiteral(call, literal, allowQuoted: IsCalcWorksheetFormula())
            : new CriteriaLiteral(PartialTextMarker, null, false, CriteriaPresence.None);
        if (literalCriterion is not { } criterionLiteral) { return null; }

        FormulaArea? literalArea = typedText?.Bounds;
        var initiallyUnequal = false;
        var presence = criterionLiteral.Presence;
        var hasPresence = presence != CriteriaPresence.None;
        if (typedText is null && (!columns || firstThresholdQualified || criterionLiteral.Quoted is not null
            || criterionLiteral.ExplicitDecimal || hasPresence))
        {
            if (!IsCalcWorksheetFormula()) { return null; }
            literalArea = AlignedOrderedCriteriaArea(call, first, allowQualified: true);
            if (literalArea is null)
            {
                if (BoundedForwardCriteriaArea(call.Arguments[first]) is not { } firstArea
                    || BoundedForwardCriteriaArea(call.Arguments[first + 2]) is null
                    || first != 0 && BoundedForwardCriteriaArea(call.Arguments[0]) is null)
                { return null; }
                literalArea = firstArea;
                initiallyUnequal = true;
            }
            else if ((criterionLiteral.Quoted is not null || hasPresence) && !IsWithinCriteriaAreaLimit(literalArea))
            { return null; }
        }

        var firstRange = !liveFirst && typedText is { } firstText ? firstText.Reference : TokenText(call.Arguments[first]);
        var secondRange = liveFirst && typedText is { } secondText ? secondText.Reference : TokenText(call.Arguments[first + 2]);
        var (authoredRange, other) = liveFirst ? (firstRange, secondRange) : (secondRange, firstRange);
        var range = orderedText?.SingletonOrderedRange ?? authoredRange;
        var literalText = criterionLiteral.Source;
        var qualifiedAreas = firstRange.Contains('!') || secondRange.Contains('!') || first != 0 && values.Contains('!');
        var shortNames = (qualifiedAreas || firstThresholdQualified) && call.Name is ("SUMIFS" or "AVERAGEIFS");
        var excel = literalArea is { } bounds
            ? CompileMixedLiveNumericReduction(call.Name, values, other, criterionLiteral.Number, criterionLiteral.Quoted, presence,
                typedText?.Match, range, criterion, bounds, compactBindings: shortNames, shortNames, initiallyUnequal,
                singleTextCell: typedText is { BareCell: true })
            : CompileLiveOrderedCriteriaResult(call, range, values, criterion.Comparison, criterion.Input, CriteriaPredicate(literal, other, out _));
        // Match a marker in the Calc-compatible array. The XLSX may reopen with
        // different search settings, but the generated text test already made the decision.
        var nativeKeys = typedText is { } text
            ? CalcPartialTextMarkerArea(text, CalcPartialTextMarkers(other, text.Match)) : other;
        var nativeFirst = liveFirst ? firstRange : nativeKeys;
        var nativeSecond = liveFirst ? nativeKeys : secondRange;
        var native = NativeCall(NativeCriteriaName(call.Name), first == 0
            ? [nativeFirst, liveFirst ? criterion.Text : literalText, nativeSecond, liveFirst ? literalText : criterion.Text]
            : [values, nativeFirst, liveFirst ? criterion.Text : literalText, nativeSecond, liveFirst ? literalText : criterion.Text]);

        // A missing value range remains #REF! in Calc, including after reload.
        // Leave criterion range failures to native Calc, where reload can change their error code.
        var checkShapeBeforeValues = first == 1
            && (initiallyUnequal || criterionLiteral.Quoted is not null || hasPresence || typedText is not null);
        if (first == 1 && !checkShapeBeforeValues) { native = GuardCriteriaReference($"ISREF({values})", native); }
        var valueReference = first == 1 && !checkShapeBeforeValues ? $"ISREF({values})," : "";
        var valueSize = first == 1 ? $",ROWS({values})=ROWS({range})" : "";
        var size = $"ROWS({other})=ROWS({range}){valueSize}";
        if (literalArea is not null)
        {
            size += $",COLUMNS({other})=COLUMNS({range})";
            if (first == 1)
            {
                size += $",COLUMNS({values})=COLUMNS({range}),ROWS({values})*COLUMNS({values})<={Dimension(SheetGeometry.MaxRows)}";
            }
            else if (initiallyUnequal || hasPresence || typedText is not null)
            {
                size += $",ROWS({range})*COLUMNS({range})<={Dimension(SheetGeometry.MaxRows)}";
            }
        }
        if (hasPresence || typedText is not null)
        {
            var overLimit = $"IFERROR(ROWS({range})*COLUMNS({range})>{Dimension(SheetGeometry.MaxRows)},FALSE())";
            native = $$"""IF({{overLimit}},VALUE("range size"),{{native}})""";
        }
        excel = $"IF(AND({size}),{excel},VALUE(\"range size\"))";
        excel = GuardCriteriaReference($"AND({valueReference}ISREF({other}),ISREF({range}))", excel);
        // Calc gives a live threshold error priority over failed vectors in either order.
        var input = criterion.Input;
        var result = $"IF({CalcRegexAvailable},{native},{excel})";
        if (checkShapeBeforeValues)
        {
            // With a lost value range, differing criterion extents can still win.
            var criteriaSize = $"AND(ROWS({other})=ROWS({range}),COLUMNS({other})=COLUMNS({range}))";
            var lostValues = $$"""IF(IFERROR({{criteriaSize}},TRUE()),{{ReferenceErrorFormula}},VALUE("range size"))""";
            result = $"IF(IFERROR(ISREF({values}),FALSE()),{result},{lostValues})";
        }
        var bareText = typedText is { BareCell: true };
        var projectionError = bareText
            ? BareTextProjectionError(other, BareTextExcelError, liveFirst ? [] : [authoredRange, criterion.Text]) : "";
        if (bareText && !liveFirst) { result = GuardBareTextProjection(other, result, projectionError); }
        var expression = GuardCriteriaReference($"ISREF({criterion.Reference})", $"IF(ISERROR({input}),{input},{result})");
        if (bareText && liveFirst) { expression = GuardBareTextProjection(other, expression, projectionError); }
        if (literalArea is not null)
        {
            var limit = qualifiedAreas || firstThresholdQualified ? MaxFormulaLength - CriteriaExcelSaveLengthAllowance : MaxFormulaLength;
            if (expression.Length > limit || !FitsNesting(expression)) { return null; }
            arrayFormula = true;
            var nativeName = NativeCriteriaName(call.Name);
            var name = call.Name is MinIfs or MaxIfs ? nativeName[6..] : nativeName;
            var description = typedText is null ? criterionLiteral.Description : "case-sensitive partial text criterion";
            var crossedDeletion = bareText && !liveFirst ? BareTextCrossedDeletionDiagnostic : "";
            context.Unsupported($"The XLSX {name} retains one live ordered criterion and a {description}. Deleted criteria can retain #REF! where Calc reopens with Err:504. Excel uses #VALUE! for unequal ranges where Calc reports Err:502.{crossedDeletion}");
            return expression;
        }
        if (call.Name == "AVERAGEIFS") { return FinishLiveOrderedReduction(call.Name, expression, singlePair: false); }
        CheckNesting(expression, call.Name);
        context.Unsupported(call.Name is MinIfs or MaxIfs
            ? "The XLSX MINIFS or MAXIFS formula retains #REF! for a deleted criteria range. Calc can reopen the ODS with Err:504 for that range. Lossy conversion retains the live criteria."
            : "The XLSX COUNTIFS or SUMIFS formula retains #REF! for a deleted criteria range. Calc can reopen the ODS with Err:504 for that range. Lossy conversion retains the live criteria.");
        return expression;
    }

    private string? TryCompileLocalizedTextNumericCount(MappedCall call)
    {
        if (call.Name != "COUNTIFS" || call.Arguments.Count != 4 || !IsCalcWorksheetFormula()
            || call.LocalizedTextNumericCriterion is not { } exact
            || AlignedCriteriaArea(call.Arguments[0], call.Arguments[2], allowQualified: true) is not { } area
            || !IsWithinCriteriaAreaLimit(area))
        { return null; }

        var criterionSite = (exact.Opening, exact.Opening + 1);
        var exactFirst = Unwrap(call.Arguments[1]) == criterionSite;
        if ((!exactFirst && Unwrap(call.Arguments[3]) != criterionSite)
            || tokens[exact.Opening].Text != exact.Native
            || ReadLiveOrderedCriterion(call, exactFirst ? 3 : 1) is not { } ordered)
        { return null; }

        if (UsesCompactLocalizedTextCount(call, exact.Grouping, area)) { return TryCompileCompactLocalizedTextCriteria(call); }
        var exactRange = TokenText(call.Arguments[exactFirst ? 0 : 2]);
        var orderedRange = TokenText(call.Arguments[exactFirst ? 2 : 0]);
        const string number = "_xlpm.criteria.decimal";
        var reduction = CompileMixedLiveNumericReduction(call.Name, exactRange, exactRange, number, quoted: null,
            CriteriaPresence.None, textMatch: null, orderedRange, ordered, area,
            compactBindings: false, shortNames: false, initiallyUnequal: false, singleTextCell: false);
        var rows = $"ROWS({exactRange})";
        var columns = $"COLUMNS({exactRange})";
        var shape = $"AND({rows}=ROWS({orderedRange}),{columns}=COLUMNS({orderedRange}),"
            + $"{rows}*{columns}<={Dimension(SheetGeometry.MaxRows)})";
        var sized = $$"""IF({{shape}},{{reduction}},VALUE("range size"))""";
        var orderedRangeReference = $"ISREF({orderedRange})";
        var areaReferences = exactFirst ? $"ISREF({exactRange})" : $"AND(ISREF({exactRange}),{orderedRangeReference})";
        var guarded = GuardCriteriaReference(areaReferences, sized);
        // The ordered threshold can supply the dominant error in either order. Keep parsing outside MAP.
        var parse = CompileLocalizedTextNumber(exact.Reference, exact.DecimalPoint, exact.Grouping, allocateName: null,
            bindOverflowPrefix: false, compactOrdinarySpace: false);
        var excel = $"_xlfn.LET({number},{parse},IF(ISERROR({number}),{number},{guarded}))";
        // An exact-first formula observes deletion of the ordered range before a parse error.
        if (exactFirst) { excel = GuardCriteriaReference(orderedRangeReference, excel); }
        var native = NativeCall(call.Name, exactFirst
            ? [exactRange, exact.Native, orderedRange, ordered.Text]
            : [orderedRange, ordered.Text, exactRange, exact.Native]);
        var result = $"IF({CalcRegexAvailable},{native},{excel})";
        var expression = GuardCriteriaReference($"ISREF({ordered.Reference})", $"IF(ISERROR({ordered.Input}),{ordered.Input},{result})");
        if (expression.Length > MaxFormulaLength - CriteriaExcelSaveLengthAllowance || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        context.Unsupported("The XLSX COUNTIFS retains its parsed localized text criterion and its live ordered criterion. "
            + "Excel can retain #REF! where Calc reopens a deleted criteria range with Err:504. "
            + "Excel uses #VALUE! for unequal ranges or an area with more than 1,048,576 positions after an edit. "
            + "Excel can round long decimals or flush subnormal numbers to zero.");
        return expression;
    }

    private string? TryCompileLocalizedTextNumericCountWithTwoThresholds(MappedCall call)
    {
        if (call.Name != "COUNTIFS" || call.Arguments.Count != 6 || !IsCalcWorksheetFormula()
            || call.LocalizedTextNumericCriterion is not { } exact)
        { return null; }

        var site = (exact.Opening, exact.Opening + 1);
        var index = Unwrap(call.Arguments[1]) == site ? 0
            : Unwrap(call.Arguments[3]) == site ? 1
            : Unwrap(call.Arguments[5]) == site ? 2 : -1;
        if (index < 0 || tokens[exact.Opening].Text != exact.Native) { return null; }
        var exactArgument = call.Arguments[index * 2];
        var firstIndex = index == 0 ? 2 : 0;
        var secondIndex = index == 2 ? 2 : 4;
        var firstArgument = call.Arguments[firstIndex];
        var secondArgument = call.Arguments[secondIndex];
        if (ReadLiveOrderedCriterion(call, firstIndex + 1) is not { } first
            || ReadLiveOrderedCriterion(call, secondIndex + 1) is not { } second
            || AlignedCriteriaArea(firstArgument, exactArgument, allowQualified: true) is not { } area
            || AlignedCriteriaArea(firstArgument, secondArgument, allowQualified: true) is null
            || !IsWithinCriteriaAreaLimit(area))
        { return null; }

        if (UsesCompactLocalizedTextCount(call, exact.Grouping, area)) { return TryCompileCompactLocalizedTextCriteria(call); }
        var exactRange = TokenText(exactArgument);
        var firstRange = TokenText(firstArgument);
        var secondRange = TokenText(secondArgument);
        var binding = 0;
        var number = Name();
        var scope = new LetScope("_xlpm.", nested: false, Name);
        var key = scope.Bind("exact", exactRange);
        var left = scope.Bind("left", firstRange);
        var right = scope.Bind("right", secondRange);
        var rows = scope.Bind("rows", $"ROWS({key})");
        var columns = scope.Bind("columns", $"COLUMNS({key})");
        var matcher = scope.Bind("matcher", OrderedGroupMatcher(new LetScope("_xlpm.c.", nested: true, Name),
            Name(), Name(), Name(), Name(), Name(), includesLiteral: true, sharedDifference: null));
        const string shapeError = """VALUE("x")""";
        var size = $"AND({SameExtent(left)},{SameExtent(right)},{rows}*{columns}<={Dimension(SheetGeometry.MaxRows)})";
        var count = scope.Finish($"IF({size},{MapCriteriaAreaCount(key, area, MatchAt)},{shapeError})", logical: false, out _);
        var parse = CompileLocalizedTextNumber(exact.Reference, exact.DecimalPoint, exact.Grouping, allocateName: null,
            bindOverflowPrefix: false, compactOrdinarySpace: false);
        var guardFirst = Threshold(first, Reference(firstRange, count));
        var laterExtent = $"AND(ROWS({secondRange})=ROWS({exactRange}),COLUMNS({secondRange})=COLUMNS({exactRange}))";
        var beforeFirst = Reference(exactRange, $"IF({laterExtent},{guardFirst},{shapeError})");
        // The later ordered threshold is checked first. Moving the parsed criterion
        // changes which range error and shape check can precede an earlier error.
        var excel = index switch
        {
            0 => Reference(secondRange, ThresholdValue(first, Reference(firstRange, Parse(Reference(exactRange, count))))),
            1 => Reference(secondRange, Parse(beforeFirst)),
            _ => Parse(Reference(secondRange, beforeFirst)),
        };
        // An absent early threshold must remain a reference error when Calc
        // reopens the XLSX, including when a later parsed criterion can win.
        var firstForCalc = index == 0 ? first.Text
            : $"\"{first.Comparison}\"&{Reference(first.Reference, first.Input)}";
        List<string> nativeArguments = [firstRange, firstForCalc, secondRange, second.Text];
        nativeArguments.InsertRange(index * 2, [exactRange, exact.Native]);
        var native = NativeCall(call.Name, nativeArguments);
        var editor = $"IF({CalcRegexAvailable},{native},{excel})";
        // Keep the first ordered input's deleted reference visible to Calc after XLSX reopen.
        if (index == 0) { editor = Reference(first.Reference, editor); }
        var expression = Threshold(second, editor);
        if (expression.Length > MaxFormulaLength - CriteriaExcelSaveLengthAllowance || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        context.Unsupported("The XLSX COUNTIFS retains its parsed localized text criterion and two live ordered criteria. "
            + "Excel can retain #REF! where Calc reopens a deleted input with Err:504 or Err:517. "
            + "Excel uses #VALUE! for unequal ranges or an area with more than 1,048,576 positions after an edit. "
            + "Excel can round long decimals or flush subnormal numbers to zero.");
        return expression;

        string Name() => CompactCriteriaBinding(binding++, extended: true);
        string SameExtent(string range) => $"ROWS({range})={rows},COLUMNS({range})={columns}";
        string MatchAt(string indices)
            => $"{OrderedGroupMatch(matcher, key, indices, number, "0", "0", quoted: null)}"
               + $"*{Match(left, first, indices)}*{Match(right, second, indices)}";
        string Match(string range, LiveOrderedCriterion criterion, string indices)
            => OrderedGroupMatch(matcher, range, indices, criterion.Input, criterion.Comparison[0] == '>' ? "1" : "-1",
                criterion.Comparison.Length == 2 ? "0" : "1", quoted: null);
        string Parse(string next) => $"_xlfn.LET({number},{parse},IF(ISERROR({number}),{number},{next}))";
        static string Reference(string range, string value) => GuardCriteriaReference($"ISREF({range})", value);
        static string Threshold(LiveOrderedCriterion criterion, string value)
            => Reference(criterion.Reference, ThresholdValue(criterion, value));
        static string ThresholdValue(LiveOrderedCriterion criterion, string value)
            => $"IF(ISERROR({criterion.Input}),{criterion.Input},{value})";
    }

    private bool UsesCompactLocalizedTextCount(MappedCall call, string grouping, FormulaArea area)
        // Qualified linear areas also need owner bindings to survive sheet renames.
        => (grouping is DotDecimalPoint or SpaceGrouping or NoBreakGrouping or StraightApostropheGrouping or CurlyApostropheGrouping
            or ArabicThousandsGrouping
            || area.First.Row == area.Last.Row || area.First.Column == area.Last.Column)
            && call.Arguments.Any(argument => TokenText(argument).Contains('!'));

    private string? TryCompileCompactLocalizedTextCriteria(MappedCall call)
    {
        var countOnly = call.Name == "COUNTIFS";
        var numericFold = call.Name is "SUMIFS" or "AVERAGEIFS";
        var offset = countOnly ? 0 : 1;
        if (!(countOnly && call.Arguments.Count is 4 or 6 or 8
                || (numericFold || call.Name is MinIfs or MaxIfs) && call.Arguments.Count is 5 or 7 or 9)
            || !IsCalcWorksheetFormula()
            || call.LocalizedTextNumericCriterion is not { } exact || tokens[exact.Opening].Text != exact.Native)
        { return null; }

        if (call.Arguments.Count == 9 && (exact.DecimalPoint, exact.Grouping) != (ArabicDecimalPoint, SpaceGrouping))
        { return null; }

        var lastIndex = (call.Arguments.Count - offset) / 2 - 1;
        var site = (exact.Opening, exact.Opening + 1);
        var parsedIndex = 0;
        while (parsedIndex <= lastIndex && Unwrap(call.Arguments[offset + parsedIndex * 2 + 1]) != site)
        { parsedIndex++; }
        if (parsedIndex > lastIndex) { return null; }
        var lastOrderedIndex = parsedIndex == lastIndex ? lastIndex - 1 : lastIndex;

        var basis = call.Arguments[offset];
        if (BoundedForwardCriteriaArea(basis) is not { } area)
        { return null; }

        var pairs = new (string Range, LiveOrderedCriterion? Ordered)[lastIndex + 1];
        for (var index = 0; index < pairs.Length; index++)
        {
            var range = call.Arguments[offset + 2 * index];
            var reference = TokenText(range);
            if (index != 0 && !IsBoundedAlignedCriteriaArea(basis, range, allowQualified: true))
            { return null; }
            if (index == parsedIndex)
            {
                pairs[index] = (reference, null);
                continue;
            }

            if (ReadLiveOrderedCriterion(call, offset + 2 * index + 1) is not { } ordered)
            { return null; }
            pairs[index] = (reference, ordered);
        }

        string? values = null;
        if (!countOnly)
        {
            if (!IsBoundedAlignedCriteriaArea(basis, call.Arguments[0], allowQualified: true)) { return null; }
            values = TokenText(call.Arguments[0]);
        }
        var qualified = values?.Contains('!') == true || exact.Reference.Contains('!') || pairs.Any(pair => pair.Range.Contains('!')
            || pair.Ordered is { } ordered && ordered.Reference.Contains('!'));
        if (call.Arguments.Count == 9 && (area.First.Row == area.Last.Row || area.First.Column == area.Last.Column))
        { return null; }

        var binding = 0;
        var number = Name();
        var rows = Name();
        var columns = Name();
        var renameGrowth = 0;
        var ownership = new LetScope("_xlpm.", nested: false, Name);
        var parsedReference = exact.Reference;
        var nativeParsed = exact.Native;
        if (qualified)
        {
            if (values?.Contains('!') == true) { values = BindReference("values", values); }
            for (var index = 0; index < pairs.Length; index++)
            {
                var (range, ordered) = pairs[index];
                var rangeReference = BindReference("area", range);
                if (ordered is { } threshold && threshold.Reference.Contains('!'))
                {
                    var reference = BindReference("input", threshold.Reference);
                    var input = NativeCall("N", [reference]);
                    ordered = new(threshold.Comparison, input, reference, '"' + threshold.Comparison + '"' + "&" + input);
                }
                pairs[index] = (rangeReference, ordered);
            }
            if (parsedReference.Contains('!'))
            {
                parsedReference = BindReference("text", parsedReference);
                nativeParsed = FutureCall("NUMBERVALUE", [NativeCall("T", [parsedReference]), exact.DecimalPoint, exact.Grouping]);
            }
        }

        var reduction = new LetScope("_xlpm.", nested: false, Name);
        var editor = new LetScope("_xlpm.", nested: false, Name);
        var ranges = pairs.Select(pair => numericFold && qualified ? pair.Range
            : (qualified ? editor : reduction).Bind("area", pair.Range)).ToArray();
        var operands = pairs.Select((pair, index) => pair.Ordered is { } ordered ? BindOperand(ordered, index) : number).ToArray();
        string? sharedDifference = null;
        if (numericFold)
        {
            // The criteria comparison and compensated fold compare the same
            // positive magnitudes. Share that calculation to leave room for renames.
            var left = Name();
            var right = Name();
            var difference = new LetScope("_xlpm.", nested: false, Name);
            var approximate = BindCalcApproximateDifference(difference, left, right, approximate: null, comparison: true);
            sharedDifference = reduction.Bind("difference",
                FutureCall("LAMBDA", [left, right, difference.Finish(approximate, logical: false, out _)]));
        }
        var matcher = reduction.Bind("matcher", OrderedGroupMatcher(new LetScope("_xlpm.", nested: true, Name),
            Name(), Name(), Name(), Name(), Name(), includesLiteral: true, sharedDifference));
        const string shapeError = """VALUE("x")""";
        string result;
        if (values is { } data)
        {
            var samples = Name();
            if (numericFold)
            {
                // Flatten in Calc's column-first order for both selected errors and summation.
                var selectedArea = SelectedCriteriaValues(MatchAt(null), data);
                reduction.BindName(samples, $"_xlfn.TOCOL({selectedArea},0,TRUE())");
            }
            else
            {
                BindSelectedCriteriaArea(reduction, data, samples, MatchAt, bindCoordinates: true, Name, (rows, columns));
            }
            var selected = numericFold
                ? CompileSelectedCriteriaAreaReduction(call.Name, samples, compactVector: true, Name, Name(), sharedDifference)
                : CompileSelectedCriteriaAreaReduction(call.Name, samples, compactVector: false);
            var evaluated = reduction.Finish(selected, logical: false, out _);
            result = GuardCriteriaReference($"ISREF({data})",
                $"IF(AND(ROWS({data})={rows},COLUMNS({data})={columns}),{evaluated},{shapeError})");
        }
        else
        {
            result = reduction.Finish(MapCriteriaAreaCount(ranges[0], area, MatchAt), logical: false, out _);
        }
        var parse = CompileLocalizedTextNumber(parsedReference, exact.DecimalPoint, exact.Grouping, Name, bindOverflowPrefix: qualified,
            compactOrdinarySpace: qualified && call.Arguments.Count == 9);
        var excel = $"IF({rows}*{columns}<={Dimension(SheetGeometry.MaxRows)},{result},{shapeError})";
        // Read pairs from right to left. The latest ordered input gets the outer
        // error guard even when the parsed criterion is the final pair.
        for (var index = 0; index <= parsedIndex; index++)
        {
            excel = GuardPair(index, excel, bindExtent: index == lastIndex);
        }
        if (parsedIndex == lastIndex)
        {
            excel = $"_xlfn.LET({number},{parse},IF(ISERROR({number}),{number},{excel}))";
        }
        else
        {
            // Complete the guards to the right of the parsed pair before
            // evaluating the parser. A separate LET binding keeps those
            // guards off the parser's nesting path when Calc reads the XLSX.
            var status = Name();
            var preceding = "0";
            for (var index = parsedIndex + 1; index <= lastIndex; index++)
            {
                preceding = GuardPair(index, preceding, bindExtent: false);
            }
            excel = $"_xlfn.LET({Extent(ShapeRange(lastIndex))},{status},{preceding},"
                + $"{number},IF(ISERROR({status}),{status},{parse}),IF(ISERROR({number}),{number},{excel}))";
        }

        if (qualified) { excel = editor.Finish(excel, logical: false, out _); }

        List<string> nativeArguments = values is { } nativeValues ? [nativeValues] : [];
        for (var index = 0; index < pairs.Length; index++)
        {
            var (range, ordered) = pairs[index];
            nativeArguments.Add(range);
            if (ordered is not { } criterion) { nativeArguments.Add(nativeParsed); }
            else if (index == lastOrderedIndex) { nativeArguments.Add(criterion.Text); }
            else
            {
                var validInput = GuardCriteriaReference($"ISREF({criterion.Reference})", criterion.Input);
                nativeArguments.Add($"\"{criterion.Comparison}\"&{validInput}");
            }
        }
        var nativeName = NativeCriteriaName(call.Name);
        var native = NativeCall(nativeName, nativeArguments);
        var latest = pairs[lastOrderedIndex].Ordered;
        if (latest is not { } last) { return null; }
        var expression = GuardThreshold(last, $"IF({CalcRegexAvailable},{native},{excel})");
        if (qualified) { expression = ownership.Finish(expression, logical: false, out _); }
        if (expression.Length + renameGrowth > MaxFormulaLength - CriteriaExcelSaveLengthAllowance || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        var thresholds = lastIndex switch { 1 => "one live ordered criterion", 2 => "two live ordered criteria", _ => "three live ordered criteria" };
        var function = countOnly || numericFold ? call.Name : nativeName[6..];
        context.Unsupported($"The XLSX {function} retains its parsed localized text criterion and {thresholds}. "
            + "Excel can retain #REF! where Calc reopens a deleted input with Err:504 or Err:517. "
            + "Excel uses #VALUE! for unequal ranges or an area with more than 1,048,576 positions after an edit. "
            + "Excel can round long decimals or flush subnormal numbers to zero.");
        return expression;

        string BindReference(string role, string reference)
        {
            // Reserve for a full 31-character Excel sheet name, including
            // surrounding quotes and doubling every embedded apostrophe.
            const int maxQuotedSheetNameLength = 2 + 2 * 31;
            var separator = reference.LastIndexOf('!');
            if (separator >= 0) { renameGrowth += Math.Max(0, maxQuotedSheetNameLength - separator); }
            return ownership.Bind(role, reference);
        }

        string GuardPair(int index, string value, bool bindExtent)
        {
            var (range, ordered) = pairs[index];
            var shape = ShapeRange(index);
            if (index == lastIndex)
            {
                if (bindExtent) { value = $"_xlfn.LET({Extent(shape)},{value})"; }
            }
            else
            {
                value = $"IF(AND(ROWS({shape})={rows},COLUMNS({shape})={columns}),{value},{shapeError})";
            }
            value = GuardCriteriaReference($"ISREF({range})", value);
            if (index == lastOrderedIndex || ordered is not { } criterion) { return value; }
            return qualified ? $"IF(ISERROR({operands[index]}),{operands[index]},{value})" : GuardThreshold(criterion, value);
        }

        string ShapeRange(int index) => qualified ? ranges[index] : pairs[index].Range;
        string BindOperand(LiveOrderedCriterion criterion, int index)
            => qualified
                ? editor.Bind("threshold", index == lastOrderedIndex ? criterion.Input
                    : GuardCriteriaReference($"ISREF({criterion.Reference})", criterion.Input))
                : reduction.Bind("threshold", criterion.Input);

        string Extent(string range) => $"{rows},ROWS({range}),{columns},COLUMNS({range})";
        string Name() => CompactCriteriaBinding(binding++, extended: true);
        string MatchAt(string? indices)
            => string.Join('*', pairs.Select((pair, index) => OrderedGroupMatch(matcher, ranges[index], indices, operands[index],
                pair.Ordered is { } ordered ? ordered.Comparison[0] == '>' ? "1" : "-1" : "0",
                pair.Ordered is { Comparison.Length: 1 } ? "1" : "0", quoted: null)));
        static string GuardThreshold(LiveOrderedCriterion criterion, string value)
            => GuardCriteriaReference($"ISREF({criterion.Reference})", $"IF(ISERROR({criterion.Input}),{criterion.Input},{value})");
    }

    private static string MatchPartialText(string reference, PartialTextMatch match)
        => $"--IF(ISTEXT({reference}),{MatchPartialTextValue(reference, match)},FALSE())";

    private static string CalcPartialTextMarkers(string reference, PartialTextMatch match)
        => $$"""IF(ISTEXT({{reference}}),IF({{MatchPartialTextValue(reference, match)}},{{PartialTextMarker}},""),"")""";

    private static string MatchPartialTextValue(string value, PartialTextMatch match)
    {
        if (match.Anchor == PartialTextAnchor.Both)
        {
            return $"IFERROR(EXACT({value},{match.Needle}),FALSE())";
        }

        // The literal is bounded ASCII. Searching an equally wide end slice
        // keeps the exact position and preserves the existing nontext/error result.
        var inspected = match.Anchor switch
        {
            PartialTextAnchor.Start => $"LEFT({value},{Dimension(match.Needle.Length - 2)})",
            PartialTextAnchor.End => $"RIGHT({value},{Dimension(match.Needle.Length - 2)})",
            _ => value
        };
        return $"ISNUMBER(FIND({match.Needle},{inspected}))";
    }

    private string? TryCompileThreeCriteriaWithOrderedThresholds(MappedCall call, int offset, string values, bool partialTextOnly)
    {
        if (call.Name is not ("COUNTIFS" or "SUMIFS" or "AVERAGEIFS" or MinIfs or MaxIfs) || call.Arguments.Count != offset + 6
            || !partialTextOnly && !IsCalcWorksheetFormula())
        { return null; }

        var initial = ReadLiveOrderedCriterion(call, offset + 1);
        var middle = ReadLiveOrderedCriterion(call, offset + 3);
        var final = ReadLiveOrderedCriterion(call, offset + 5);
        if (initial is not { } first || middle is not { } second || final is not { } third)
        {
            var literalIndex = initial is null ? 0 : middle is null ? 1 : 2;
            var literalRange = call.Arguments[offset + literalIndex * 2];
            var literalArgument = call.Arguments[offset + literalIndex * 2 + 1];
            var (left, right) = literalIndex switch
            {
                0 => (middle, final),
                1 => (initial, final),
                _ => (initial, middle)
            };
            if (left is not { } firstLive || right is not { } secondLive) { return null; }
            if (partialTextOnly)
            {
                if (ReadPartialTextProjection(literalRange, literalArgument) is not { } text) { return null; }
                var marker = new OrderedCriteriaLiteral(literalIndex, text.Reference,
                    new(PartialTextMarker, null, false, CriteriaPresence.None));
                return TryCompileOrderedLiteralCriteriaGroup(call, offset, values, firstLive, secondLive, marker, text);
            }
            if (ReadOrderedCriteriaLiteral(call, literalArgument, allowQuoted: true) is not { } criterionLiteral)
            { return null; }

            var literal = new OrderedCriteriaLiteral(literalIndex, TokenText(literalRange), criterionLiteral);
            return TryCompileOrderedLiteralCriteriaGroup(call, offset, values, firstLive, secondLive, literal, typedText: null);
        }
        if (PartialCellMatching) { return null; }

        var firstArea = call.Arguments[offset];
        var secondArea = call.Arguments[offset + 2];
        var thirdArea = call.Arguments[offset + 4];
        // The aligned-area carrier handles qualified thresholds. Keep the
        // earlier legacy columns and relative singletons on their local path.
        var qualifiedThreshold = first.Reference.Contains('!') || second.Reference.Contains('!') || third.Reference.Contains('!');
        var columns = !qualifiedThreshold && IsLocalCriteriaVector(firstArea, out var height)
            && IsLocalCriteriaVector(secondArea, out var secondHeight) && secondHeight == height
            && IsLocalCriteriaVector(thirdArea, out var thirdHeight) && thirdHeight == height
            && (offset == 0 || IsLocalCriteriaVector(call.Arguments[0], out var valueHeight) && valueHeight == height);
        var singleton = !qualifiedThreshold && !columns && IsExplicitLocalRelativeSingleton(firstArea)
            && IsExplicitLocalRelativeSingleton(secondArea) && IsExplicitLocalRelativeSingleton(thirdArea)
            && (offset == 0 || IsExplicitLocalRelativeSingleton(call.Arguments[0]));
        var area = !columns && !singleton && AlignedCriteriaArea(firstArea, thirdArea, allowQualified: true) is not null
            ? AlignedOrderedCriteriaArea(call, offset, allowQualified: true) : null;
        if (!columns && !singleton && area is null) { return null; }

        return TryCompileLiveOrderedCriteriaGroup(call, offset, values, first, second, (TokenText(thirdArea), third), area, bindAreaCoordinates: false);
    }

    private FormulaArea? AlignedOrderedCriteriaArea(MappedCall call, int offset, bool allowQualified)
    {
        if (offset != 0 && !IsBoundedAlignedCriteriaArea(call.Arguments[offset], call.Arguments[0], allowQualified))
        { return null; }

        return AlignedCriteriaArea(call.Arguments[offset], call.Arguments[offset + 2], allowQualified);
    }

    private static string NativeCriteriaName(string function) => function switch
    {
        MinIfs => "_xlfn.MINIFS",
        MaxIfs => "_xlfn.MAXIFS",
        _ => function
    };

    private readonly record struct OrderedCriteriaLiteral(int Index, string Range, CriteriaLiteral Criterion);

    private readonly record struct CriteriaLiteral(string Number, string? Quoted, bool ExplicitDecimal, CriteriaPresence Presence)
    {
        public string Source => Quoted ?? Number;
        public string Description => Presence == CriteriaPresence.Blank ? "physical blank criterion"
            : Presence == CriteriaPresence.Occupied ? "physical occupancy criterion"
            : ExplicitDecimal ? "numeric criterion with explicit decimal separators"
            : Quoted is null ? "numeric literal"
            : Quoted[^2] == '%' ? "quoted integer percentage"
            : Number.AsSpan().SequenceEqual(Quoted.AsSpan(1, Quoted.Length - 2))
                ? "quoted canonical integer" : "quoted integer with an explicit sign or padding";
    }

    private CriteriaLiteral? ReadOrderedCriteriaLiteral(MappedCall call, (int Start, int End) argument, bool allowQuoted)
    {
        if (PartialCellMatching) { return allowQuoted ? ReadPresenceCriterion(argument) : null; }
        if (TryNumericLiteral(argument, out _)) { return new(TokenText(argument), null, false, CriteriaPresence.None); }
        if (!allowQuoted) { return null; }
        var (start, end) = Unwrap(argument);
        if (end == start + 1 && call.ExplicitDecimalCriterion is { Opening: var opening } && opening == start)
        { return new(tokens[start].Text, null, true, CriteriaPresence.None); }
        if (end != start + 1 || tokens[start].Text is not { Length: >= 3 } token
            || token[0] != '"' || token[^1] != '"')
        { return null; }

        // Keep the text spelling for exact matching and the native criterion.
        // Normalize only the numeric operand within Excel's 15 decimal digits.
        var number = token.AsSpan(1, token.Length - 2);
        var percent = number[^1] == '%';
        var firstDigit = number[0] is '+' or '-' ? 1 : 0;
        var digits = number[firstDigit..(percent ? ^1 : ^0)];
        if (digits.Length is 0 or > 15 || digits.IndexOfAnyExceptInRange('0', '9') >= 0)
        { return null; }
        if (percent)
        {
            var value = decimal.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
            var scaled = (number[0] == '-' ? -value : value) / 100m;
            return new(scaled.ToString("0.##", CultureInfo.InvariantCulture), token, false, CriteriaPresence.None);
        }
        var magnitude = digits.TrimStart('0');
        var numeric = magnitude.IsEmpty ? "0"
            : number[0] == '-' ? string.Concat("-", magnitude) : magnitude.ToString();
        return new(numeric, token, false, CriteriaPresence.None);
    }

    private CriteriaLiteral? ReadPresenceCriterion((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1 || tokens[start].Text is not { Length: >= 2 } token
            || token[0] != '"' || token[^1] != '"')
        { return null; }

        // Calc also treats these explicit operators as physical presence tests
        // after reopening the XLSX with its normal whole-cell settings.
        if (token is "\"\"" or "\"=\"") { return new("\"=\"", null, false, CriteriaPresence.Blank); }
        var pattern = token.AsSpan(1, token.Length - 2);
        if (token == "\"<>\""
            || MatchingSyntax == FormulaMatchSyntax.Wildcard && pattern.IndexOfAnyExcept('*') < 0
            || MatchingSyntax == FormulaMatchSyntax.RegularExpression && token == "\"(?s).*\"")
        { return new("\"<>\"", null, false, CriteriaPresence.Occupied); }
        return null;
    }

    private static string? MatchCriteriaPresence(string reference, CriteriaPresence presence) => presence switch
    {
        CriteriaPresence.Blank => $"--ISBLANK({reference})",
        CriteriaPresence.Occupied => $"--NOT(ISBLANK({reference}))",
        _ => null
    };

    private static string MatchQuotedNumericCriterion(string range, string quoted, string numericMatch)
        => $"IF(ISTEXT({range}),--EXACT({range},{quoted}),{numericMatch})";

    private string? TryCompileOrderedLiteralCriteriaGroup(MappedCall call, int offset, string values, LiveOrderedCriterion first,
        LiveOrderedCriterion second, OrderedCriteriaLiteral literal, PartialTextCriterion? typedText)
    {
        var count = offset == 0;
        var bareText = typedText is { BareCell: true };
        var valueArea = count ? null : ReadArea(call.Arguments[0]);
        FormulaArea? Bounds(int index) => typedText is { } text && literal.Index == index
            ? text.Bounds : ReadArea(call.Arguments[offset + index * 2]);
        FormulaArea? ReadArea((int Start, int End) argument) => typedText is { } text
            ? BoundedPartialTextCompanionArea(argument, text) : BoundedForwardCriteriaArea(argument);
        if (Bounds(0) is not { } firstArea || Bounds(1) is not { } secondArea || Bounds(2) is not { } thirdArea
            || !count && valueArea is null)
        { return null; }

        var presence = literal.Criterion.Presence;
        var hasPresence = presence != CriteriaPresence.None;
        // The compensated sum and average also need room for Excel's saved
        // spelling after the worksheet owners have been renamed.
        var compactTextNumeric = typedText is not null && call.Name is ("SUMIFS" or "AVERAGEIFS");
        var compactReferenceChecks = compactTextNumeric && typedText is { Bounds: var textBounds } && IsSingleCell(textBounds);
        // Use the short invalid number to retain Calc's Err:502 alongside
        // Excel's #VALUE! even when deletion selects the other branch.
        var groupedDecimal = literal.Criterion.ExplicitDecimal && call.ExplicitDecimalCriterion is { Grouped: true };
        var shapeError = compactTextNumeric || groupedDecimal ? """VALUE("x")""" : """VALUE("range size")""";
        var guardFalse = compactTextNumeric || groupedDecimal ? "0" : "FALSE()";
        var criteriaAligned = SameCriteriaAreaExtents(firstArea, secondArea) && SameCriteriaAreaExtents(firstArea, thirdArea);
        var checkCriteriaBeforeValues = valueArea is { } valueBounds
            && (literal.Criterion.Quoted is not null || hasPresence || typedText is not null
                || !criteriaAligned || !SameCriteriaAreaExtents(firstArea, valueBounds));
        var firstArgument = call.Arguments[offset + (literal.Index == 0 ? 2 : 0)];
        var secondArgument = call.Arguments[offset + (literal.Index == 2 ? 2 : 4)];
        var firstRange = TokenText(firstArgument);
        var secondRange = TokenText(secondArgument);
        if (typedText is { } projection && IsSingleCell(projection.Bounds))
        {
            firstRange = PartialTextCompanionRange(firstArgument, literal.Index == 0 ? secondArea : firstArea);
            secondRange = PartialTextCompanionRange(secondArgument, literal.Index == 2 ? secondArea : thirdArea);
            if (valueArea is { } selectedValues) { values = PartialTextCompanionRange(call.Arguments[0], selectedValues); }
        }
        // A collapsed text reference stays one cell after copies and structural edits.
        // Reuse that invariant to avoid repeating the text owner in long sums and averages.
        var compactSingletonShape = typedText is { } stableText && CanCollapsePartialTextArea(stableText.Bounds)
            && (compactTextNumeric || CanResizeSingleton(firstArea) || CanResizeSingleton(secondArea)
                || CanResizeSingleton(thirdArea) || valueArea is { } value && CanResizeSingleton(value));
        var anchoredText = typedText is { Match.Anchor: not PartialTextAnchor.None };
        var binding = 0;
        var firstInput = Name();
        var secondInput = Name();
        var outer = new LetScope("_xlpm.", nested: false, Name);
        if (!anchoredText)
        {
            outer.BindName(firstInput, first.Input);
            outer.BindName(secondInput, second.Input);
        }
        var left = outer.Bind("left", firstRange);
        var right = outer.Bind("right", secondRange);
        var exact = outer.Bind("literal", literal.Range);
        var data = count ? left : checkCriteriaBeforeValues ? Name() : outer.Bind("values", values);
        var rows = outer.Bind("rows", $"ROWS({left})");
        var columns = outer.Bind("columns", $"COLUMNS({left})");
        var textShape = bareText || compactSingletonShape ? $"{rows}=1,{columns}=1" : SameShape(exact);
        var size = $"{SameShape(right)},{textShape},{rows}*{columns}<={Dimension(SheetGeometry.MaxRows)}";
        if (!count && !checkCriteriaBeforeValues) { size += $",{SameShape(data)}"; }

        var calculation = new LetScope("_xlpm.", nested: false, Name);
        if (checkCriteriaBeforeValues) { calculation.BindName(data, values); }
        var matcher = calculation.Bind("matcher", OrderedGroupMatcher(new LetScope("_xlpm.c.", nested: true, Name),
            Name(), Name(), Name(), Name(), Name(), includesLiteral: !hasPresence && typedText is null, sharedDifference: null));
        string reduced;
        if (bareText) { reduced = CompileSingleCriteriaReduction(call.Name, data, MatchAt("1"), calculation); }
        else if (count) { reduced = MapCriteriaAreaCount(left, criteriaAligned && !hasPresence && typedText is null ? firstArea : null, MatchAt); }
        else
        {
            var alignedDimensions = literal.Criterion.Quoted is not null || hasPresence || typedText is not null
                ? (rows, columns) : ((string, string)?)null;
            var samples = Name();
            var compactVector = call.Name is "SUMIFS" or "AVERAGEIFS";
            if (compactVector)
            {
                // Keep the ordered vector reusable, but evaluate T at each
                // position. Excel otherwise broadcasts T's first array cell.
                var selected = calculation.Bind("selected", typedText is null ? MatchAt(null) : MatchOrderedAt(null));
                BindSelectedCriteriaArea(calculation, data, samples, indices =>
                {
                    var ordered = $"INDEX({selected},{indices})";
                    return typedText is { } text ? $"{ordered}*{MatchTextAt(indices, text.Match)}" : ordered;
                }, bindCoordinates: true, Name, alignedDimensions);
            }
            else
            {
                BindSelectedCriteriaArea(calculation, data, samples, MatchAt, bindCoordinates: true, Name, alignedDimensions);
            }
            reduced = CompileSelectedCriteriaAreaReduction(call.Name, samples, compactVector, Name, Name());
        }
        var valueReference = count ? "" : $",ISREF({values})";
        if (checkCriteriaBeforeValues)
        {
            reduced = $$"""IF(AND({{SameShape(data)}}),{{reduced}},{{shapeError}})""";
        }
        var result = calculation.Finish(reduced, logical: false, out _);
        if (checkCriteriaBeforeValues)
        {
            // With unequal live criteria, Calc can report their size before a lost value area.
            result = GuardReference($"ISREF({values})", result);
        }
        var sized = $$"""IF(AND({{size}}),{{result}},{{shapeError}})""";
        var valueGuard = checkCriteriaBeforeValues ? "" : valueReference;
        // A bare text projection reaches this branch only while ISTEXT is true.
        var textReference = bareText ? "" : $",ISREF({literal.Range})";
        var validAreas = $"AND(ISREF({firstRange}){textReference}{valueGuard})";
        var excel = GuardReference(validAreas, outer.Finish(sized, logical: false, out _));
        excel = GuardThreshold(first, excel, anchoredText ? firstInput : null);
        if (literal.Index != 0)
        {
            // An extent difference between the last two criteria precedes the
            // first threshold. A missing literal range leaves threshold errors visible.
            var laterSize = compactSingletonShape
                ? MatchSingletonSize()
                : bareText ? $"AND(ROWS({secondRange})=1,COLUMNS({secondRange})=1)"
                : anchoredText ? BoundLaterShape()
                    : SameExtent(secondRange, literal.Range);
            excel = $$"""IF(IFERROR({{laterSize}},TRUE()),{{excel}},{{shapeError}})""";
        }
        excel = GuardReference($"ISREF({secondRange})", excel);

        var nativeSecond = anchoredText ? $"\"{second.Comparison}\"&{secondInput}" : second.Text;
        List<string> nativeArguments = count
            ? [firstRange, first.Text, secondRange, nativeSecond]
            : [values, firstRange, first.Text, secondRange, nativeSecond];
        // T keeps genuine text and turns other values into empty text. With
        // a nonempty needle, this avoids a second qualified reference.
        var nativeLiteral = typedText is { } textCriterion
            ? CalcPartialTextMarkerArea(textCriterion,
                $$"""IF({{MatchPartialTextValue($"T({literal.Range})", textCriterion.Match)}},{{PartialTextMarker}},"")""")
            : literal.Range;
        nativeArguments.InsertRange(offset + literal.Index * 2, [nativeLiteral, literal.Criterion.Source]);
        var nativeName = NativeCriteriaName(call.Name);
        var native = NativeCall(nativeName, nativeArguments);
        if (hasPresence || typedText is not null)
        {
            var overLimit = $"IFERROR(ROWS({firstRange})*COLUMNS({firstRange})>{Dimension(SheetGeometry.MaxRows)},{guardFalse})";
            native = $$"""IF({{overLimit}},{{shapeError}},{{native}})""";
        }
        var nativeReferences = $"AND({CalcRegexAvailable},ISREF({first.Reference}){valueReference})";
        var calc = groupedDecimal ? nativeReferences : $"IFERROR({nativeReferences},{guardFalse})";
        // When the literal is last, Calc's XLSX native call can give its
        // missing range priority over the last dynamic threshold's error.
        var combined = $"IF({calc},{native},{excel})";
        // An invalid bare projection takes precedence over thresholds to its left.
        var projectionError = bareText ? literal.Index switch
        {
            0 => BareTextProjectionError(literal.Range, GuardThreshold(first, BareTextExcelError),
                [firstRange, first.Text, secondRange, second.Text]),
            1 => BareTextProjectionError(literal.Range, BareTextExcelError, [secondRange, second.Text]),
            _ => BareTextProjectionError(literal.Range, BareTextExcelError, [])
        } : "";
        if (bareText && literal.Index != 2)
        {
            combined = GuardBareTextProjection(literal.Range, combined, projectionError);
        }
        var expression = GuardThreshold(second, combined, anchoredText ? secondInput : null);
        if (bareText && literal.Index == 2) { expression = GuardBareTextProjection(literal.Range, expression, projectionError); }
        if (expression.Length > MaxFormulaLength - CriteriaExcelSaveLengthAllowance || !FitsNesting(expression)) { return null; }

        arrayFormula = true;
        var name = call.Name is MinIfs or MaxIfs ? nativeName[6..] : nativeName;
        var description = typedText is null ? literal.Criterion.Description : "case-sensitive partial text criterion";
        var crossedDeletion = bareText && literal.Index != 2 ? BareTextCrossedDeletionDiagnostic : "";
        context.Unsupported($"The XLSX {name} retains two live ordered criteria and a {description}. Deleted criteria can retain #REF! where Calc reopens with Err:504. Excel uses #VALUE! for unequal ranges where Calc reports Err:502.{crossedDeletion}");
        return expression;

        string Name() => CompactCriteriaBinding(binding++, extended: true);

        string SameShape(string range) => $"ROWS({range})={rows},COLUMNS({range})={columns}";

        static bool CanResizeSingleton(FormulaArea area) => IsSingleCell(area) && !CanCollapsePartialTextArea(area);

        static string SameExtent(string first, string second)
            => $"AND(ROWS({first})=ROWS({second}),COLUMNS({first})=COLUMNS({second}))";

        string BoundLaterShape()
        {
            // Use each owner once so the editable anchor remains within Excel's
            // save limit when both worksheet names grow.
            var scope = new LetScope("_xlpm.", nested: false, Name);
            var ordered = scope.Bind("ordered", secondRange);
            var projected = scope.Bind("projected", literal.Range);
            return scope.Finish(SameExtent(ordered, projected), logical: true, out _);
        }

        string MatchSingletonSize()
        {
            // The text reference stays one cell after copies and structural edits.
            // Comparing the other area to one avoids repeating the sheet name.
            var singleton = $"ROWS({secondRange})*COLUMNS({secondRange})=1";
            return bareText ? singleton : $"IF(ISREF({literal.Range}),{singleton},1)";
        }

        string MatchAt(string? indices)
        {
            var exactMatch = typedText is { } text ? MatchTextAt(indices, text.Match)
                : MatchCriteriaPresence(LiteralCell(indices), presence)
                  ?? OrderedGroupMatch(matcher, exact, indices, literal.Criterion.Number, "0", "0", literal.Criterion.Quoted);
            return $"{MatchOrderedAt(indices)}*{exactMatch}";
        }

        string MatchOrderedAt(string? indices)
            => $"{MatchOrdered(left, first, firstInput, indices)}*{MatchOrdered(right, second, secondInput, indices)}";

        string MatchOrdered(string range, LiveOrderedCriterion criterion, string input, string? indices)
            => OrderedGroupMatch(matcher, range, indices, input, criterion.Comparison[0] == '>' ? "1" : "-1",
                criterion.Comparison.Length == 2 ? "0" : "1", quoted: null);

        string LiteralCell(string? indices) => indices is null ? exact : $"INDEX({exact},{indices})";

        string MatchTextAt(string? indices, PartialTextMatch match)
            => $"--{MatchPartialTextValue($"T({LiteralCell(indices)})", match)}";

        string GuardThreshold(LiveOrderedCriterion criterion, string expression, string? binding = null)
        {
            var input = binding ?? criterion.Input;
            var checkedResult = $"IF(ISERROR({input}),{input},{expression})";
            if (binding is not null)
            {
                var scope = new LetScope("_xlpm.", nested: false);
                scope.BindName(binding, criterion.Input);
                checkedResult = scope.Finish(checkedResult, logical: false, out _);
            }
            return GuardReference($"ISREF({criterion.Reference})", checkedResult);
        }

        string GuardReference(string test, string value)
        {
            if (!compactTextNumeric && !groupedDecimal) { return GuardCriteriaReference(test, value); }

            // These predicates contain only scalar ISREF tests. Even a deleted
            // reference yields false, so compact checks need no extra error wrapper.
            var predicate = compactReferenceChecks || groupedDecimal ? test : $"IFERROR({test},0)";
            return $"IF({predicate},{value},{ReferenceErrorFormula})";
        }
    }

    // Matching endpoint anchors keep one cell when copied. Retain both endpoints
    // when the area can change shape after copying.
    private static bool CanCollapsePartialTextArea(FormulaArea area)
    {
        if (!IsSingleCell(area)) { return false; }
        var first = area.First;
        var last = area.Last;
        return first.FixedColumn == last.FixedColumn && first.FixedRow == last.FixedRow
            && (first.FixedSheet == last.FixedSheet || !first.FixedColumn && !first.FixedRow);
    }

    private static string PartialTextRange(string reference, FormulaArea area)
        => CanCollapsePartialTextArea(area) ? reference[..^(area.Last.Address.Length + 1)] : reference;

    private string PartialTextCompanionRange((int Start, int End) argument, FormulaArea area)
    {
        var source = tokens[Unwrap(argument).Start];
        return source.ExplicitRange && CanCollapsePartialTextArea(area)
            ? PartialTextRange(source.Text, area) : TokenText(argument);
    }

    private const string BareTextExcelError = """VALUE("x")""";
    private const string BareTextCrossedDeletionDiagnostic =
        " With a nontext bare projection and a deleted later criteria range, Excel can show #VALUE! while Calc reports a reference error before reopening.";

    private static string BareTextProjectionError(string reference, string excelError, string[] laterCriteria)
    {
        // The array-capable IF keeps this operand legal in Excel's parser.
        // Calc evaluates later criteria to preserve deleted-range and threshold error precedence.
        var projected = $"IF(ISTEXT({reference}),_xlfn.HSTACK(0),0)";
        var native = NativeCall(laterCriteria.Length == 0 ? "COUNTIF" : "COUNTIFS", [projected, "0", .. laterCriteria]);
        return $"IF({CalcRegexAvailable},{native},{excelError})";
    }

    private static string GuardBareTextProjection(string reference, string value, string error)
        => $"IF(ISTEXT({reference}),{value},{error})";

    private static string CalcPartialTextMarkerArea(PartialTextCriterion text, string markers)
    {
        // Calc can save equal endpoints as a bare cell. Keep a matrix on
        // reopen and a non-range operand when the text reference was deleted.
        return CanCollapsePartialTextArea(text.Bounds) ? $"IF(ISREF({text.Reference}),_xlfn.HSTACK({markers}),0)" : markers;
    }

    private FormulaArea? PartialTextProjectionArea(int index)
        => BoundedPartialTextArea((index, index + 1));

    private FormulaArea? BoundedPartialTextCompanionArea((int Start, int End) argument, PartialTextCriterion text)
        => IsSingleCell(text.Bounds)
            ? BoundedPartialTextArea(argument)
            : BoundedForwardCriteriaArea(argument);

    // A direct one-cell companion is a reference in either spelling.
    // The computed text projection separately preserves its bare-cell behavior.
    private FormulaArea? BoundedPartialTextArea((int Start, int End) argument)
    {
        if (BoundedForwardCriteriaArea(argument) is { } forward) { return forward; }
        if (DirectCriteriaArea(argument) is not { } area || !IsSingleCell(area))
        { return null; }

        return CanCollapsePartialTextArea(area) || area.First.FixedSheet == area.Last.FixedSheet
            ? area : null;
    }

    private FormulaArea? BoundedForwardCriteriaArea((int Start, int End) argument)
        => DirectCriteriaArea(argument) is { } area && IsForwardCriteriaArea(area)
            && SameWorksheet(area) && IsWithinCriteriaAreaLimit(area) ? area : null;

    private static string OrderedGroupMatcher(LetScope scope, string valid, string key, string rawParameter, string direction,
        string inclusive, bool includesLiteral, string? sharedDifference)
    {
        var raw = scope.Bind("raw", rawParameter);
        var rendered = scope.Bind("t.text", BindCalcNumberText(scope, "t.", raw, pointwise: false,
            forOrderedThreshold: sharedDifference is not null, out var integral));
        var threshold = scope.Bind("threshold", BindOrderedCriteriaThreshold(scope, raw, rendered, integral));
        // A numeric literal bypasses the decimal rounding of a live ordered threshold.
        if (includesLiteral) { threshold = scope.Bind("bound", $"IF({direction}=0,{raw},{threshold})"); }
        var (available, difference) = BindComparisonDifference(scope, key, threshold, unscaledComparison: false, sharedDifference, out _);
        var compare = $"IF({available},SIGN({difference}),SIGN({key})-SIGN({threshold}))";
        if (includesLiteral) { compare = scope.Bind("comparison", compare); }
        var qualified = includesLiteral ? $"IF({direction}=0,{compare}=0,{direction}*{compare}>={inclusive})"
            : $"{direction}*{compare}>={inclusive}";
        var mask = scope.Finish($"IF({valid},--({qualified}),0)", logical: false, out _);
        return FutureCall("LAMBDA", [valid, key, rawParameter, direction, inclusive, mask]);
    }

    private static string OrderedGroupMatch(string matcher, string range, string? indices, string input, string sign, string limit, string? quoted)
    {
        var cell = indices is null ? range : $"INDEX({range},{indices})";
        var match = $"{matcher}({NumericCriteriaKey(cell)},IFERROR({cell}*1,0),{input},{sign},{limit})";
        if (quoted is not null) { match = MatchQuotedNumericCriterion(cell, quoted, match); }
        return indices is null ? match : SkipBlankCriteriaCell(cell, match);
    }

    private string? TryCompileLiveOrderedCriteriaGroup(MappedCall call, int offset, string values, LiveOrderedCriterion first,
        LiveOrderedCriterion second, (string Range, LiveOrderedCriterion Criterion)? third, FormulaArea? alignedArea, bool bindAreaCoordinates)
    {
        var qualifiedThreshold = first.Reference.Contains('!') || second.Reference.Contains('!')
            || third is { } thirdThreshold && thirdThreshold.Criterion.Reference.Contains('!');
        var hasValues = offset != 0;
        var nativePriority = call.Name is "AVERAGEIFS" or MinIfs or MaxIfs;
        var authoredSingleton = alignedArea is null && (third is not null
            ? IsExplicitLocalRelativeSingleton(call.Arguments[offset])
            : call.Name is "COUNTIFS" or MinIfs or MaxIfs
                && IsExplicitRelativeSingleton(call.Arguments[offset], allowQualified: true));
        var firstRange = TokenText(call.Arguments[offset]);
        var secondRange = TokenText(call.Arguments[offset + 2]);
        var compactArea = alignedArea is not null && call.Name is ("SUMIFS" or "AVERAGEIFS");
        var compactQualifiedArea = compactArea && (qualifiedThreshold
            || third is { } qualifiedPair && (values.Contains('!') || firstRange.Contains('!')
                || secondRange.Contains('!') || qualifiedPair.Range.Contains('!')));
        bindAreaCoordinates |= compactQualifiedArea;
        var shortNames = compactQualifiedArea && qualifiedThreshold && third is not null;
        var binding = 0;
        var valid = LocalName("zv", "keyvalid");
        var key = LocalName("zk", "keynum");
        var rawParameter = LocalName("zr", "rawnum");
        var direction = LocalName("zd", "direction");
        var inclusive = LocalName("zi", "inclimit");
        var matcher = LocalName("zm", "matcher");
        var selected = LocalName("zs", "sel");
        // A standalone third comparator lives in one private LAMBDA. Its bindings
        // need no invocation index, leaving room for longer worksheet addresses.
        var prefix = third is null ? CalendarPrefix(call, "_xlpm.c.", nested: true) : "_xlpm.c.";
        Func<string>? allocateName = compactArea ? AllocateAreaBinding : null;
        var predicate = OrderedGroupMatcher(new LetScope(prefix, nested: true, allocateName), valid, key, rawParameter,
            direction, inclusive, includesLiteral: false, sharedDifference: null);
        var data = call.Name is MinIfs or MaxIfs ? prefix + "samples" : "_xlpm.val";
        var reduction = hasValues
            ? CompileCriteriaGroupReduction(call.Name, selected, values, data)
            : $"SUMPRODUCT({selected})";
        var excel = alignedArea is { } area
            ? hasValues ? CompileAreaReduction() : $"_xlfn.LET({matcher},{predicate},{MapCriteriaAreaCount(firstRange, area, MatchGroup)})"
            : $"_xlfn.LET({matcher},{predicate},{selected},{MatchGroup(null)},{reduction})";
        var size = hasValues ? $",ROWS({values})=ROWS({firstRange})" : "";
        if (alignedArea is not null)
        {
            size += $",COLUMNS({firstRange})=COLUMNS({secondRange})";
            if (hasValues)
            {
                size += $",COLUMNS({values})=COLUMNS({firstRange}),ROWS({values})*COLUMNS({values})<={Dimension(SheetGeometry.MaxRows)}";
            }
        }
        excel = $$"""IF(AND(ROWS({{firstRange}})=ROWS({{secondRange}}){{size}}),{{excel}},VALUE("range size"))""";
        var firstReference = $"ISREF({firstRange})";
        var valueReference = hasValues ? $"ISREF({values})" : "";
        var references = hasValues ? $"AND({firstReference},{valueReference})" : firstReference;
        excel = $"IF({references},{excel},{ReferenceErrorFormula})";
        var nativeName = NativeCriteriaName(call.Name);
        var native = third is { } lastPair
            ? NativeCall(nativeName, hasValues
                ? [values, firstRange, first.Text, secondRange, second.Text, lastPair.Range, lastPair.Criterion.Text]
                : [firstRange, first.Text, secondRange, second.Text, lastPair.Range, lastPair.Criterion.Text])
            : NativeCall(nativeName, hasValues
                ? [values, firstRange, first.Text, secondRange, second.Text]
                : [firstRange, first.Text, secondRange, second.Text]);
        var result = excel;
        if (!nativePriority && third is null && alignedArea is null)
        {
            var calc = hasValues ? GuardCriteriaReference(valueReference, native) : native;
            result = $"IF({CalcRegexAvailable},{calc},{excel})";
        }
        // Each live threshold error precedes its own range failure, in reverse authored order.
        var afterSecond = PreserveError(first, result);
        if (third is { } thirdPair)
        {
            // Calc discovers a second/third extent mismatch before it examines the first threshold.
            var laterSize = $"ROWS({secondRange})=ROWS({thirdPair.Range})";
            if (alignedArea is not null) { laterSize = $"AND({laterSize},COLUMNS({secondRange})=COLUMNS({thirdPair.Range}))"; }
            afterSecond = $$"""IF({{laterSize}},{{afterSecond}},VALUE("range size"))""";
        }
        var expression = PreserveError(second, $"IF(ISREF({secondRange}),{afterSecond},{ReferenceErrorFormula})");
        if (third is { } finalPair)
        {
            expression = PreserveError(finalPair.Criterion,
                $"IF(ISREF({finalPair.Range}),{expression},{ReferenceErrorFormula})");
            // Use Calc's own traversal while its value range remains available.
            // Deleted value ranges need the guarded fallback after reopen.
            if (alignedArea is null)
            {
                var calc = hasValues ? $"IFERROR(AND({CalcRegexAvailable},{valueReference}),FALSE())" : CalcRegexAvailable;
                expression = $"IF({calc},{native},{expression})";
            }
        }
        else if (nativePriority && alignedArea is null)
        {
            // Let Calc order missing criteria and threshold errors natively. Keep the explicit
            // reference fallback when a deleted value range can reopen as an unknown function.
            var calcReferences = authoredSingleton
                ? $"{valueReference},ISREF({first.Reference}),ISREF({second.Reference})"
                : valueReference;
            expression = $"IF(IFERROR(AND({CalcRegexAvailable},{calcReferences}),FALSE()),{native},{expression})";
        }
        if (alignedArea is not null)
        {
            // Let Calc order missing criteria natively while the thresholds and any value range remain valid.
            var referencesForCalc = $"ISREF({first.Reference}),ISREF({second.Reference})";
            if (third is { } lastCriterion) { referencesForCalc += $",ISREF({lastCriterion.Criterion.Reference})"; }
            if (hasValues) { referencesForCalc += $",{valueReference}"; }
            var calc = $"IFERROR(AND({CalcRegexAvailable},{referencesForCalc}),FALSE())";
            expression = $"IF({calc},{native},{expression})";
        }
        var qualifiedExtremum = call.Name is (MinIfs or MaxIfs)
            && (values.Contains('!') || firstRange.Contains('!') || secondRange.Contains('!')
                || third is { } pair && pair.Range.Contains('!'));
        var lengthLimit = bindAreaCoordinates || qualifiedExtremum || qualifiedThreshold || authoredSingleton
            ? MaxFormulaLength - CriteriaExcelSaveLengthAllowance : MaxFormulaLength;
        if (expression.Length > lengthLimit)
        {
            // Preserve formulas that already fit. Use short bindings and pass each sample's
            // coordinates directly when longer addresses would exceed the XLSX limit.
            return compactArea && third is not null && !bindAreaCoordinates
                ? TryCompileLiveOrderedCriteriaGroup(call, offset, values, first, second, third, alignedArea, bindAreaCoordinates: true)
                : null;
        }
        if (!FitsNesting(expression)) { return null; }
        arrayFormula = true;
        var name = call.Name is MinIfs or MaxIfs ? nativeName[6..] : nativeName;
        context.Unsupported(third is not null
            ? $"The XLSX {name} retains three live ordered criteria. Deleted criteria can retain #REF! where Calc reopens with Err:504. Excel uses #VALUE! for unequal ranges where Calc reports Err:502."
            : nativePriority
            ? $"An XLSX {name} with a deleted criteria range can produce #REF! or give priority to a live threshold error. Calc can reopen the ODS with Err:504. For unequal ranges Excel uses #VALUE! and Calc reports Err:502. Lossy conversion retains both live criteria."
            : $"The XLSX {call.Name} formula retains #REF! for a deleted criteria range and #VALUE! for unequal ranges. Calc can reopen the ODS with Err:504 and reports Err:502 for unequal ranges. Lossy conversion retains both live criteria.");
        return expression;

        string LocalName(string compact, string ordinary)
            => shortNames ? AllocateAreaBinding() : "_xlpm." + (bindAreaCoordinates ? compact : ordinary);

        string AllocateAreaBinding()
            => bindAreaCoordinates ? CompactCriteriaBinding(binding++, shortNames) : "_xlpm.g" + Dimension(++binding);

        string CompileAreaReduction()
        {
            var outer = new LetScope("_xlpm.", nested: false, allocateName);
            outer.BindName(matcher, predicate);
            var samples = LocalName("zp", "val");
            var extremum = call.Name is MinIfs or MaxIfs;
            if (extremum)
            {
                BindSelectedCriteriaArea(outer, values, samples, MatchGroup, bindCoordinates: false);
            }
            else
            {
                // Bind each mask once over its direct area, then flatten the matching values in Calc traversal order.
                var sampleArea = values;
                if (compactQualifiedArea)
                {
                    // The native branch retains its direct references. Bind the Excel
                    // ranges once so renamed worksheet prefixes do not repeat in the map.
                    var left = outer.Bind("left", firstRange);
                    var right = outer.Bind("right", secondRange);
                    sampleArea = outer.Bind("values", values);
                    var thirdKeys = third is { } last ? outer.Bind("third", last.Range) : null;
                    outer.BindName(selected, MatchRanges(null, left, right, thirdKeys));
                }
                else { outer.BindName(selected, MatchGroup(null)); }
                BindSelectedCriteriaArea(outer, sampleArea, samples, indices => $"INDEX({selected},{indices})",
                    bindAreaCoordinates, allocateCoordinateName: shortNames ? allocateName : null, alignedDimensions: null);
            }
            var reductionNames = compactQualifiedArea ? allocateName : null;
            var firstError = shortNames ? AllocateAreaBinding() : "_xlpm.err";
            return outer.Finish(CompileSelectedCriteriaAreaReduction(call.Name, samples, compactVector: !extremum, reductionNames, firstError),
                logical: false, out _);
        }

        string MatchGroup(string? indices) => MatchRanges(indices, firstRange, secondRange, third?.Range);

        string MatchRanges(string? indices, string left, string right, string? thirdKeys)
        {
            var matched = $"{Match(left, first)}*{Match(right, second)}";
            if (third is { } last) { matched += $"*{Match(thirdKeys ?? last.Range, last.Criterion)}"; }
            return matched;

            string Match(string range, LiveOrderedCriterion criterion)
            {
                var sign = criterion.Comparison[0] == '>' ? "1" : "-1";
                var limit = criterion.Comparison.Length == 2 ? "0" : "1";
                return OrderedGroupMatch(matcher, range, indices, criterion.Input, sign, limit, quoted: null);
            }
        }

        static string PreserveError(LiveOrderedCriterion criterion, string other)
            => GuardCriteriaReference($"ISREF({criterion.Reference})", $"IF(ISERROR({criterion.Input}),{criterion.Input},{other})");
    }

    private static string CompactCriteriaBinding(int index, bool extended)
    {
        // C and R are reserved names. The additional single letters keep
        // repeated bindings short without introducing A1 or R1C1 references.
        const string ascii = "ABDEFGHIJKLMNOPQSTUVWXYZ";
        const string additional = "ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠΡΣΤΥΦΧΨΩАБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯЁ甲乙丙丁戊己庚辛壬癸子丑寅卯辰巳午未申酉戌亥";
        var alphabet = extended ? ascii + additional : ascii;
        return "_xlpm." + (index < alphabet.Length
            ? alphabet[index].ToString()
            : "_" + XlsxWriter.ColumnName(index - alphabet.Length + 1));
    }

    private static string CompileCriteriaGroupReduction(string function, string mask, string values, string data)
    {
        var sample = SelectedCriteriaValues(mask, values);
        if (function is MinIfs or MaxIfs)
        {
            return $"{data},{sample},{CompileSelectedExtremum(function, values, data, "_xlpm.firsterr")}";
        }

        return $"{data},{sample},{CompileSelectedCriteriaSumOrAverage(function, values, data, columnVector: false, allocateName: null, "_xlpm.err")}";
    }

    private static string CompileSelectedCriteriaSumOrAverage(
        string function, string values, string data, bool columnVector, Func<string>? allocateName, string firstError)
        => CompileSelectedCriteriaSumOrAverage(function, values, data, columnVector, allocateName, firstError, sharedDifference: null);

    private static string CompileSelectedCriteriaSumOrAverage(
        string function, string values, string data, bool columnVector, Func<string>? allocateName, string firstError, string? sharedDifference)
    {
        var position = SelectedErrorPosition(data, values);
        var reduction = CompensatedNumericReduction(data, "_xlpm.a", average: function is "AVERAGEIF" or "AVERAGEIFS", columnVector, allocateName, sharedDifference);
        return $"{firstError},{position},IF(ISNA({firstError}),{reduction},INDEX({data},{firstError},1))";
    }

    private static string SelectedCriteriaValues(string mask, string values)
        => $$"""IF({{mask}},IF(ISBLANK({{values}}),"",{{values}}),"")""";

    private static string CompileSelectedExtremum(string function, string values, string data, string firstError)
    {
        // Excel can collapse a singleton to a scalar. Read its error directly
        // and keep excluded text out of a scalar call to MIN/MAX.
        var extremum = function == MinIfs ? "MIN" : "MAX";
        var single = AggregateNumericValues(data, "0");
        var multiple = AggregateNumericValues(data, "\"\"");
        var match = $"MATCH(1,--ISERROR({data}),0)";
        return $"IF(ROWS({values})=1,IF(ISERROR({data}),{data},{single}),"
            + $"_xlfn.LET({firstError},{match},IF(ISNA({firstError}),{extremum}({multiple}),INDEX({data},{firstError},1))))";
    }

    private static string SelectedErrorPosition(string data, string values)
        // MATCH does not find a scalar error mask after a live range shrinks to one row.
        => $"IF(ROWS({values})=1,IF(ISERROR({data}),1,#N/A),MATCH(1,--ISERROR({data}),0))";

    private string? FinishLiveOrderedReduction(string name, string expression, bool singlePair)
    {
        // The compensated branch can exceed the bound at long grid coordinates.
        // Retain the established cache-only path before changing formula state.
        if (expression.Length > MaxFormulaLength || !FitsNesting(expression)) { return null; }
        arrayFormula = true;
        context.Unsupported(name == "COUNTIF"
            ? "The XLSX COUNTIF formula retains #REF! for a deleted criteria range unless a live threshold returns an error. Lossy conversion retains the live criterion."
            : singlePair
            ? $"The XLSX {name} formula retains #REF! for a deleted criteria or value range. Calc can reopen the ODS with Err:504 for a deleted criteria range. For unequal ranges Excel uses #VALUE! and Calc reports Err:502. Lossy conversion retains the live criterion."
            : $"The XLSX {name} formula retains #REF! for a deleted criteria range. Calc can reopen the ODS with Err:504 for that range. Lossy conversion retains the live criteria.");
        return expression;
    }

    private static string GuardCriteriaReference(string test, string value)
        => $"IF(IFERROR({test},FALSE()),{value},{ReferenceErrorFormula})";

    private bool IsDirectLocalCriteriaArea((int Start, int End) argument)
        => DirectCriteriaArea(argument) is { First.Sheet: null, Last.Sheet: null };

    private FormulaArea? DirectCriteriaArea((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start] is
        {
            AuthoredReference: true, ContainsAbsentWorksheet: false,
            Area: { First.Shape: 0, Last.Shape: 0 } area
        } ? area : null;
    }

    private bool IsLocalCriteriaVector((int Start, int End) argument, out int length)
    {
        var (start, end) = Unwrap(argument);
        length = 0;
        return end == start + 1 && tokens[start] is
            { AuthoredReference: true, Area: { First.Sheet: null, Last.Sheet: null } area }
            && area.First.Row < area.Last.Row && VectorLength(argument, out length);
    }

    private string? CompileMultipleCriteria(MappedCall call, bool wholeCell)
    {
        var first = call.Name == "COUNTIFS" ? 0 : 1;
        if (call.Arguments.Count < first + 2 || (call.Arguments.Count - first) % 2 != 0
            || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (wholeCell && PartialCellMatching && TryCompilePartialTextCriteria(call, first) is { } typedText)
        { return typedText; }
        var basis = StaticArea(call.Arguments[0]);
        if (basis is null) { return null; }
        if (PartialCellMatching)
        {
            return (wholeCell ? TryCompileCombinedOrderedCriteria(call, first, basis.Value.Text, orderedText: null)
                ?? TryCompileThreeCriteriaWithOrderedThresholds(call, first, basis.Value.Text, partialTextOnly: false) : null)
                ?? UnsupportedReference("Matching formulas require supported calculation settings; the formula is omitted.");
        }
        if (wholeCell)
        {
            if (TryCompilePairedBareNumericCriteria(call, first, basis.Value.Text) is { } equality) { return equality; }
            if (TryCompileMixedLiveNumericCriteria(call, first, basis.Value.Text) is { } mixed) { return mixed; }
            if (TryCompileSingleOrderedCriteria(call, basis.Value.Text) is { } singlePair) { return singlePair; }
            if (TryCompileThreeCriteriaWithOrderedThresholds(call, first, basis.Value.Text, partialTextOnly: false) is { } threeCriteria) { return threeCriteria; }
            if (TryCompileLocalizedTextNumericCount(call) is { } localizedText) { return localizedText; }
            if (TryCompileLocalizedTextNumericCountWithTwoThresholds(call) is { } localizedThree) { return localizedThree; }
            if (call.Arguments.Count is 5 or 7 or 8 or 9 && TryCompileCompactLocalizedTextCriteria(call) is { } compactLocalized) { return compactLocalized; }
            if (TryCompileCombinedOrderedCriteria(call, first, basis.Value.Text, orderedText: null) is { } ordered) { return ordered; }
        }
        var bounds = CriteriaBounds(basis.Value.Area);
        var predicates = new List<string>((call.Arguments.Count - first) / 2); var nesting = 0;
        for (var index = first; index < call.Arguments.Count; index += 2)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var area = index == 0 ? basis : StaticArea(call.Arguments[index]);
            if (area is null) { return null; }
            var rectangle = CriteriaBounds(area.Value.Area);
            if (rectangle.Right - rectangle.Left != bounds.Right - bounds.Left || rectangle.Bottom - rectangle.Top != bounds.Bottom - bounds.Top)
            { return UnsupportedReference("Multiple-criteria ranges must have identical row and column counts."); }
            var predicate = CriteriaPredicate(call.Arguments[index + 1], area.Value.Text, out var depth);
            if (predicate is null) { return null; }
            predicates.Add(predicate); nesting = Math.Max(nesting, depth);
        }
        var mask = string.Join("*", predicates.Select(predicate => "(" + predicate + ")"));
        return CompileCriteriaResult(call.Name, mask, basis.Value.Text, nesting);
    }

    private string CompileCriteriaResult(string function, string predicate, string values, int nesting)
    {
        var count = function is "COUNTIF" or "COUNTIFS";
        var average = function is "AVERAGEIF" or "AVERAGEIFS";
        var extrema = function is MinIfs or MaxIfs;
        var depth = count ? nesting + 1 : average ? Math.Max(5, nesting + 1) : Math.Max(4, nesting + 2);
        if (extrema && namedDefinition) { depth++; }
        if (functions + depth > 64) { Limit("A translated criteria formula exceeds the XLSX 64-function nesting bound."); }
        arrayFormula = true;
        if (count) { return "SUMPRODUCT(" + predicate + ")"; }
        if (average)
        {
            // Explicit counts avoid consumers counting FALSE exclusions as zero.
            // LET evaluates the shared matching mask once.
            const string mask = "_xlpm.OdsOox.Criteria.mask";
            return "_xlfn.LET(" + mask + "," + predicate + ",SUMPRODUCT(IF(" + mask + ",IF(ISTEXT(" + values
                + ")+ISLOGICAL(" + values + "),0," + values + "*1),0))/SUMPRODUCT(" + mask + "*ISNUMBER(" + values
                + ")*NOT(ISLOGICAL(" + values + "))))";
        }
        if (extrema)
        {
            // A text sentinel keeps excluded entries and matched blanks out of the extremum.
            // Multiplication converts selected logicals to numbers and keeps selected errors.
            var reduction = function == MinIfs ? "MIN" : "MAX";
            var expression = reduction + "(IF(" + predicate + ",IF(ISTEXT(" + values + ")+ISBLANK(" + values
                + "),\"\"," + values + "*1),\"\"))";
            // Defined names have no worksheet array metadata. SUMPRODUCT supplies array context.
            return namedDefinition ? "SUMPRODUCT(" + expression + ")" : expression;
        }
        return "SUMPRODUCT(IF(" + predicate + ",IF(ISTEXT(" + values + "),0," + values + "*1),0))";
    }

    private string? CriteriaPredicate((int Start, int End) argument, string range, out int nesting)
    {
        nesting = 2;
        var (start, end) = Unwrap(argument);
        if (start == end) { Invalid(); }
        var text = string.Concat(tokens.GetRange(start, end - start).Select(t => t.Text));
        if (text is "TRUE()" or "FALSE()") { return Numeric(text == "TRUE()" ? "1" : "0", "="); }
        if (TryNumericLiteral(argument, out _)) { return Numeric(text, "="); }
        if (end != start + 1 || text.Length < 2 || text[0] != '"' || text[^1] != '"')
        { return UnsupportedReference("Criteria expressions require a literal number, logical value or string; dynamic criteria are omitted."); }
        text = text[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        var op = "=";
        if (text.Length != 0 && text[0] is '<' or '>' or '=')
        {
            var length = text.Length > 1 && (text[0] == '<' && text[1] is '=' or '>' || text[0] == '>' && text[1] == '=') ? 2 : 1;
            op = text[..length];
            text = text[length..];
        }
        string equal;
        if (text.Length == 0)
        {
            nesting = 1;
            if (op is not ("=" or "<>")) { return UnsupportedReference("An empty ordered criterion has no implemented mapping."); }
            equal = "IFERROR(--(" + range + "=\"\"),0)";
        }
        else if (TryFiniteNumber(text, out var number))
        {
            var operand = RequiresExactNumber(text, number) ? ExpandNumber(number) : text;
            if (op is not ("=" or "<>")) { return Numeric(operand, op); }
            equal = "(" + Numeric(operand, "=") + "+" + TextPredicate(range, text) + ")";
        }
        else
        {
            if (op is not ("=" or "<>")) { return UnsupportedReference("Ordered text criteria have no implemented collation mapping."); }
            var predicate = MatchingPredicate(range, text, false, out nesting);
            if (predicate is null) { return null; }
            equal = predicate;
        }
        return op == "<>" ? "(1-(" + equal + "))" : equal;

        string Numeric(string value, string comparison) => NumericPredicate(range, value, comparison);
    }

    private (string Range, string Values) AlignCriteriaAreas(FormulaArea criteria, FormulaArea sums)
    {
        var source = CriteriaBounds(criteria);
        var destination = CriteriaBounds(sums);
        var width = Math.Min(source.Right - source.Left + 1, 16384 - destination.Left + 1);
        var height = Math.Min(source.Bottom - source.Top + 1, 1_048_576 - destination.Top + 1);
        return (Area(criteria, source.Left, source.Top, width, height), Area(sums, destination.Left, destination.Top, width, height));

        static string Area(FormulaArea value, int left, int top, int width, int height)
        {
            var fixedColumn = value.First.Column <= value.Last.Column ? value.First.FixedColumn : value.Last.FixedColumn;
            var fixedRow = value.First.Row <= value.Last.Row ? value.First.FixedRow : value.Last.FixedRow;
            var sheet = value.First.Sheet is { } name ? QuoteSheet(name) + "!" : "";
            return sheet + Address(left, top) + ":" + Address(left + width - 1, top + height - 1);
            string Address(int column, int row) => (fixedColumn ? "$" : "") + XlsxWriter.ColumnName(column) + (fixedRow ? "$" : "") + row.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static (int Left, int Top, int Right, int Bottom) CriteriaBounds(FormulaArea value)
        => (value.First.Shape == 2 ? 1 : Math.Min(value.First.Column, value.Last.Column),
            value.First.Shape == 1 ? 1 : Math.Min(value.First.Row, value.Last.Row),
            value.First.Shape == 2 ? 16384 : Math.Max(value.First.Column, value.Last.Column),
            value.First.Shape == 1 ? 1_048_576 : Math.Max(value.First.Row, value.Last.Row));
}
