using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetValidations
{
    internal const string TemporalSheetPrefix = "_OdsOoxTemporal";
    private readonly record struct TemporalTracker(int Sheet, bool FixedRow, int Axis);
    private readonly record struct TemporalAddress(int Sheet, int CallerRow, int CallerColumn, int Row, int Column);
    private Dictionary<TemporalTracker, int>? temporalTrackers;
    private List<TemporalTracker>? temporalRows;
    private Dictionary<TemporalTracker, string>? mixedTimeAxisNames;
    private List<TemporalTracker>? mixedTimeAxes;
    private int mixedTimeRowCount;
    private int mixedTimeColumnCount;
    private Dictionary<TemporalAddress, int>? temporalAddresses;
    private List<TemporalAddress>? temporalAddressRows;
    private Dictionary<(string First, string Second), int>? fixedTimeIntervals;
    private List<(string First, string Second)>? fixedTimeIntervalRows;
    internal string GroupValidationCell => "INDEX(" + CurrentValidationCell + ",1,1)";
    private string? temporalSheet;

    private bool SupportsDefaultCalendarA1TemporalTracker
        => formulas.DateCalendarSupported && !formulas.UsesR1C1StringReferences;

    private bool IsTemporalTracker(string operation, OpenFormula.LocalValidationOffset offset)
    {
        if (operation is "greaterThan" or "equal" or "notEqual")
        {
            if (!calcProducer || !SupportsDefaultCalendarA1TemporalTracker) { return false; }
        }
        else if (operation is not ("lessThan" or "greaterThanOrEqual")) { return false; }
        return offset switch
        {
            { FixedRow: true, Row: > 0, FixedColumn: false, Column: 0 } => operation == "lessThan" || SupportsDefaultCalendarA1TemporalTracker,
            { FixedRow: false, Row: 0, FixedColumn: true, Column: > 0 } => operation == "greaterThanOrEqual" || SupportsDefaultCalendarA1TemporalTracker,
            _ => false
        };
    }

    public string? TemporalTrackerFormula(string operation, OpenFormula.LocalValidationOffset offset, string sheet, string blankBound)
    {
        if (!IsTemporalTracker(operation, offset)) { return null; }
        var owner = workbook.IndexOfSheet(sheet);
        if (owner < 0) { throw new InvalidOperationException("The temporal validation owner is unknown."); }
        var tracker = new TemporalTracker(owner, offset.FixedRow, offset.FixedRow ? offset.Row : offset.Column);
        var row = temporalTrackers?.GetValueOrDefault(tracker) ?? 0;
        var known = row != 0;
        if (!known) { row = (temporalRows?.Count ?? 0) + 1; }
        if (row > SourceRows) { return null; }
        var helper = temporalSheet ??= ReserveTemporalSheetName();
        var index = row.ToString(CultureInfo.InvariantCulture);
        var axis = formulas.UsesR1C1StringReferences ? $"INDIRECT(\"{helper}!R{index}C1\",0)" : $"INDIRECT(\"{helper}!$A${index}\")";
        var bound = offset.FixedRow
            ? "INDEX($A$1:$XFD$1048576," + axis + ",COLUMN())"
            : "INDEX($A$1:$XFD$1048576,ROW()," + axis + ")";
        var rejectsText = operation is "lessThan" or "greaterThan";
        var formula = rejectsText ? GuardTextBound(bound) : $"IF(ISNA({bound}),0,{bound})";
        var limit = 255 - CurrentValidationCell.Length - blankBound.Length - "IF(ISBLANK(),,)".Length;
        if (SupportsDefaultCalendarA1TemporalTracker)
        {
            // Calc compares error-valued bounds as zero in this profile.
            // Retain legacy trackers when their longer guards exceed the native limit.
            var errorAsZero = $"IFERROR({bound},0)";
            // Against a text bound every numeric recipient is unequal.
            var normalized = operation is "equal" or "notEqual"
                ? $"IF(ISTEXT({bound}),--({CurrentValidationCell}=0),{errorAsZero})"
                : rejectsText ? GuardTextBound(errorAsZero) : errorAsZero;
            if (normalized.Length <= limit) { formula = normalized; }
            else if (operation is "greaterThan" or "equal" or "notEqual") { return null; }
        }
        if (formula.Length > limit) { return null; }
        if (!known)
        {
            Retain(64);
            (temporalTrackers ??= []).Add(tracker, row);
            (temporalRows ??= []).Add(tracker);
        }
        return formula;

        // Comparing a numeric caller with itself rejects text bounds at every magnitude.
        string GuardTextBound(string otherBound) => $"IF(ISTEXT({bound}),{CurrentValidationCell},{otherBound})";
    }

    private static bool IsMixedAxisTimeBetween(ValidationOperand first, ValidationOperand second, bool allowEmpty,
        OpenFormula.LocalValidationBase origin)
        => !allowEmpty
            ? first is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: true, Row: < 0 } column }
                && column.Column < origin.Column
                && second is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Row: > 0, Column: < 0 } }
            : first is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Row: < 0 } lower }
                && second is LocalValidationOperand { Offset: { FixedRow: true, FixedColumn: false, Column: < 0 } row }
                && lower.Column < row.Column && row.Row > origin.Row;

    public (string Lower, string Upper)? MixedAxisTimeBounds(ValidationCondition condition, ValidationRange binding,
        string sheet, string blankBound)
    {
        if (condition.MixedAxisTimeOrigin is not { } origin || origin.Row != binding.FirstRow
            || origin.Column != binding.FirstColumn || !string.Equals(origin.Sheet, sheet, StringComparison.OrdinalIgnoreCase)
            || condition.First is not LocalValidationOperand lower || condition.Second is not LocalValidationOperand upper)
        {
            return null;
        }
        var owner = workbook.IndexOfSheet(sheet);
        if (owner < 0) { throw new InvalidOperationException("The mixed-axis TIME validation owner is unknown."); }
        var fixedRow = upper.Offset.FixedRow;
        var tracker = new TemporalTracker(owner, fixedRow, fixedRow ? upper.Offset.Row : lower.Offset.Column);
        var name = mixedTimeAxisNames?.GetValueOrDefault(tracker);
        var known = name is not null;
        if (!known && (mixedTimeAxes?.Count ?? 0) >= SourceRows) { return null; }
        if (name is null)
        {
            var ordinal = (fixedRow ? mixedTimeRowCount : mixedTimeColumnCount) + 1;
            var prefix = fixedRow ? "_OdsOox.TimeAxisRow" : "_OdsOox.TimeAxisColumn";
            name = ordinal == 1 ? prefix : prefix + ordinal.ToString(CultureInfo.InvariantCulture);
        }
        var lowerFormula = lower.Offset.Formula(null, name);
        var upperFormula = upper.Offset.Formula(null, name);
        var guardLength = CurrentValidationCell.Length + blankBound.Length + "IF(ISBLANK(),,)".Length;
        if (lowerFormula.Length + guardLength > 255 || upperFormula.Length + guardLength > 255) { return null; }
        if (!known)
        {
            // Reserve a workbook name over the entire fixed axis. An anchor
            // cell could be deleted by an edit on the perpendicular axis.
            Retain(128 + 2L * name.Length);
            (mixedTimeAxisNames ??= []).Add(tracker, name);
            (mixedTimeAxes ??= []).Add(tracker);
            if (fixedRow) { mixedTimeRowCount++; }
            else { mixedTimeColumnCount++; }
        }
        return (lowerFormula, upperFormula);
    }

    private IEnumerable<DefinedFormula> MixedTimeAxisNameDefinitions()
    {
        if (mixedTimeAxes is null || mixedTimeAxisNames is null) { yield break; }
        foreach (var tracker in mixedTimeAxes)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var axis = "$" + (tracker.FixedRow ? tracker.Axis.ToString(CultureInfo.InvariantCulture) : XlsxWriter.ColumnName(tracker.Axis));
            yield return new(mixedTimeAxisNames[tracker], null, OpenFormula.QuoteSheet(workbook.Names[tracker.Sheet]) + "!" + axis + ":" + axis);
        }
    }

    private bool IsGroupedTemporalTracker(ValidationOperand first, ValidationOperand second, string operation,
        bool allowEmpty, bool allowBlankDeniedSameRow)
    {
        if (first is not LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false } lower }
            || second is not LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false } upper }) { return false; }
        if (lower.Row == 0)
        {
            return (allowEmpty || allowBlankDeniedSameRow) && IsOpposedSameRowTemporalInterval(lower, upper, operation);
        }
        if (lower.Column == 0 && upper.Column == 0)
        {
            var canTrackBothBlankPolicies = calcProducer && SupportsDefaultCalendarA1TemporalTracker;
            var above = upper.Row < 0 && (canTrackBothBlankPolicies || (operation == "between" ? allowEmpty : !allowEmpty));
            var below = lower.Row > 0 && canTrackBothBlankPolicies;
            return lower.Row < upper.Row && (above || below);
        }
        var trackCalcCorners = calcProducer && SupportsDefaultCalendarA1TemporalTracker;
        return IsOutsideCornerTemporalPair(lower, upper) && (operation == "between" || allowEmpty || trackCalcCorners)
            || trackCalcCorners && (IsOutsideCornerTemporalPair(upper, lower)
                || IsCrossedCornerTemporalPair(lower, upper) || IsCrossedCornerTemporalPair(upper, lower));
    }

    private bool IsVerticalStraddle(string type, ValidationOperand first, ValidationOperand second)
        => type is "date" or "time" && calcProducer && !formulas.UsesR1C1StringReferences
            && (formulas.DateCalendarSupported || formulas.Date1904)
            && first is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Column: 0, Row: not 0 } a }
            && second is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Column: 0, Row: not 0 } b }
            && (a.Row < 0) != (b.Row < 0);

    private bool IsSameRowTimeInterval(string type, string operation,
        ValidationOperand first, ValidationOperand second)
    {
        if (type != "time" || !calcProducer || formulas.UsesR1C1StringReferences
            || first is not LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Row: 0, Column: not 0 } left }
            || second is not LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Row: 0, Column: not 0 } right }
            || left.Column == right.Column) { return false; }

        var sameSide = (left.Column < 0) == (right.Column < 0);
        return operation switch
        {
            "between" => sameSide && (formulas.DateCalendarSupported || formulas.Date1904),
            "notBetween" => formulas.DateCalendarSupported || formulas.Date1904,
            _ => false
        };
    }

    private bool IsDefaultCalendarOpposedDateNotBetween(string type, string operation,
        ValidationOperand first, ValidationOperand second)
        => type == "date" && calcProducer && SupportsDefaultCalendarA1TemporalTracker
            && first is LocalValidationOperand left && second is LocalValidationOperand right
            && IsOpposedSameRowNotBetween(left.Offset, right.Offset, operation);

    private static bool IsOutsideCornerTemporalPair(OpenFormula.LocalValidationOffset first, OpenFormula.LocalValidationOffset second)
        => first is { Row: < 0, Column: < 0 } && second is { Row: > 0, Column: > 0 };

    private static bool IsCrossedCornerTemporalPair(OpenFormula.LocalValidationOffset first, OpenFormula.LocalValidationOffset second)
        => first is { Row: < 0, Column: > 0 } && second is { Row: > 0, Column: < 0 };

    private static bool IsOpposedSameRowTemporalInterval(OpenFormula.LocalValidationOffset lower,
        OpenFormula.LocalValidationOffset upper, string operation)
        => operation == "between" && AreOpposedSameRowBounds(lower, upper);

    private static bool IsOpposedSameRowNotBetween(OpenFormula.LocalValidationOffset first,
        OpenFormula.LocalValidationOffset second, string operation)
        => operation == "notBetween" && (AreOpposedSameRowBounds(first, second) || AreOpposedSameRowBounds(second, first));

    private static bool AreOpposedSameRowBounds(OpenFormula.LocalValidationOffset lower,
        OpenFormula.LocalValidationOffset upper)
        => lower is { FixedRow: false, FixedColumn: false, Row: 0, Column: < 0 }
            && upper is { FixedRow: false, FixedColumn: false, Row: 0, Column: > 0 };

    private static bool IsSameSideRowTemporalPair(OpenFormula.LocalValidationOffset first, OpenFormula.LocalValidationOffset second)
        => first is { FixedRow: false, FixedColumn: false, Row: 0 }
            && second is { FixedRow: false, FixedColumn: false, Row: 0 }
            && first.Column != second.Column
            && (first.Column < 0 && second.Column < 0 || first.Column > 0 && second.Column > 0);

    private static bool IsSameSideColumnTemporalPair(OpenFormula.LocalValidationOffset first, OpenFormula.LocalValidationOffset second)
        => first is { FixedRow: false, FixedColumn: false, Column: 0 }
            && second is { FixedRow: false, FixedColumn: false, Column: 0 }
            && first.Row != second.Row
            && (first.Row < 0 && second.Row < 0 || first.Row > 0 && second.Row > 0);

    private bool IsDefaultCalendarSameSideDate(string type, ValidationOperand first, ValidationOperand second)
        => type == "date" && calcProducer && SupportsDefaultCalendarA1TemporalTracker
            && first is LocalValidationOperand left && second is LocalValidationOperand right
            && IsSameSideRowTemporalPair(left.Offset, right.Offset);

    public (OpenFormula.LocalValidationBase Origin, int FirstOffset, int SecondOffset)? CalcSameSideDateConflictBand(ValidationCondition condition)
        => calcProducer && !formulas.UsesR1C1StringReferences
            && (formulas.DateCalendarSupported || formulas.Date1904 && condition.Operator == "between")
            && condition is { Type: "date", GroupedTemporalOrigin: { } origin,
                First: LocalValidationOperand first, Second: LocalValidationOperand second }
            && IsSameSideRowTemporalPair(first.Offset, second.Offset)
                ? (origin, first.Offset.Column, second.Offset.Column) : null;

    public (string Lower, string Upper)? GroupedTemporalBounds(ValidationCondition condition, ValidationRange binding,
        string sheet, string blankBound, out string? warning)
    {
        warning = null;
        if (condition is not { GroupedTemporalOrigin: { } origin, First: LocalValidationOperand first, Second: LocalValidationOperand second }
            || origin.Row != binding.FirstRow || origin.Column != binding.FirstColumn
            || !origin.Sheet.Equals(sheet, StringComparison.OrdinalIgnoreCase))
        { return null; }
        var verticalStraddle = IsVerticalStraddle(condition.Type, first, second);
        if (verticalStraddle)
        {
            if (first.Offset.Row > second.Offset.Row) { (first, second) = (second, first); }
            var height = binding.LastRow - binding.FirstRow;
            if (height == 0 || first.Offset.Row >= -height || second.Offset.Row <= height) { return null; }
        }
        var verticalDate1904 = false;
        var horizontalDate1904 = false;
        var horizontalSameSideDate1904 = false;
        if (condition.Type == "date" && !formulas.DateCalendarSupported)
        {
            if (!formulas.Date1904 || formulas.UsesR1C1StringReferences) { return null; }
            verticalDate1904 = condition.Operator == "notBetween" && IsSameSideColumnTemporalPair(first.Offset, second.Offset);
            horizontalSameSideDate1904 = IsSameSideRowTemporalPair(first.Offset, second.Offset);
            horizontalDate1904 = horizontalSameSideDate1904
                || IsOpposedSameRowNotBetween(first.Offset, second.Offset, condition.Operator);
            if (!verticalStraddle && !verticalDate1904 && !horizontalDate1904
                && !IsOpposedSameRowTemporalInterval(first.Offset, second.Offset, condition.Operator))
            { return null; }
            if (verticalDate1904 && first.Offset.Row > second.Offset.Row) { (first, second) = (second, first); }
        }
        var defaultOpposedDate = IsDefaultCalendarOpposedDateNotBetween(condition.Type, condition.Operator, first, second);
        if (defaultOpposedDate && binding.FirstRow == binding.LastRow) { return null; }
        var defaultSameSideDate = IsDefaultCalendarSameSideDate(condition.Type, first, second);
        var trackHorizontal = horizontalDate1904 || defaultOpposedDate || defaultSameSideDate
            || IsSameRowTimeInterval(condition.Type, condition.Operator, first, second);
        if (trackHorizontal)
        {
            if (first.Offset.Column > second.Offset.Column) { (first, second) = (second, first); }
            var width = binding.LastColumn - binding.FirstColumn;
            var firstColumn = first.Offset.Column;
            var secondColumn = second.Offset.Column;
            var singleColumnGroup = binding.FirstRow < binding.LastRow
                && (defaultSameSideDate || horizontalSameSideDate1904 || condition.Operator == "notBetween"
                    && AreOpposedSameRowBounds(first.Offset, second.Offset));
            // Each translated bound stays outside the group and the other bound band.
            if (width == 0 && !singleColumnGroup || Math.Abs(firstColumn) <= width || Math.Abs(secondColumn) <= width
                || secondColumn - firstColumn <= width) { return null; }
        }
        var trackCalcCorners = calcProducer && SupportsDefaultCalendarA1TemporalTracker;
        var reversedCorners = trackCalcCorners && (IsOutsideCornerTemporalPair(second.Offset, first.Offset)
            || IsCrossedCornerTemporalPair(second.Offset, first.Offset));
        if (reversedCorners) { (first, second) = (second, first); }

        var crossedCorners = trackCalcCorners && IsCrossedCornerTemporalPair(first.Offset, second.Offset);
        if ((!trackHorizontal && !FitsGroupedTemporalRange(condition.Type, first, binding))
            || verticalDate1904 && second.Offset.Row < 0 && -second.Offset.Row <= binding.LastRow - binding.FirstRow
            || origin.Row + first.Offset.Row < 1 || origin.Column + first.Offset.Column < 1
            || binding.LastRow + second.Offset.Row > SheetGeometry.MaxRows || binding.LastColumn + second.Offset.Column > SheetGeometry.MaxColumns
            || crossedCorners && (origin.Column + second.Offset.Column < 1
                || binding.LastColumn + first.Offset.Column > SheetGeometry.MaxColumns))
        { return null; }
        var blankDeniedCorners = condition.Operator == "notBetween" && !binding.Rule.AllowEmpty
            && first.Offset is { Row: < 0, Column: < 0 };
        if (reversedCorners || blankDeniedCorners || crossedCorners)
        {
            var height = binding.LastRow - binding.FirstRow;
            var width = binding.LastColumn - binding.FirstColumn;
            var overlapsRows = second.Offset.Row <= height;
            var overlapsColumns = Math.Abs(second.Offset.Column) <= width;
            // Each translated bound stays outside the recipient rectangle for crossed corners and edge cases.
            if (overlapsRows && overlapsColumns
                || (crossedCorners || overlapsRows || overlapsColumns)
                    && -first.Offset.Row <= height && Math.Abs(first.Offset.Column) <= width)
            { return null; }
        }
        var owner = workbook.IndexOfSheet(sheet);
        if (owner < 0) { throw new InvalidOperationException("The temporal validation owner is unknown."); }
        var lower = new TemporalAddress(owner, origin.Row, origin.Column, origin.Row + first.Offset.Row, origin.Column + first.Offset.Column);
        var upper = new TemporalAddress(owner, origin.Row, origin.Column, origin.Row + second.Offset.Row, origin.Column + second.Offset.Column);
        var next = (temporalAddressRows?.Count ?? 0) + 1;
        var lowerRow = temporalAddresses?.GetValueOrDefault(lower) ?? 0;
        var upperRow = temporalAddresses?.GetValueOrDefault(upper) ?? 0;
        var addLower = lowerRow == 0;
        var addUpper = upperRow == 0;
        if (addLower) { lowerRow = next++; }
        if (addUpper) { upperRow = next; }
        if (lowerRow > SourceRows || upperRow > SourceRows) { return null; }

        var left = "INDIRECT(" + TemporalAddressName(lowerRow) + ",0)";
        var right = "INDIRECT(" + TemporalAddressName(upperRow) + ",0)";
        var (lowerFormula, upperFormula) = SortedTemporalBounds(left, right, CurrentValidationCell, condition.Operator, false);
        var guardLength = CurrentValidationCell.Length + blankBound.Length + "IF(ISBLANK(),,)".Length;
        if (lowerFormula.Length + guardLength + 1 > 255
            || upperFormula.Length + (binding.Rule.AllowEmpty ? guardLength : 0) + 1 > 255) { return null; }
        temporalSheet ??= ReserveTemporalSheetName();
        if (addLower) { AddAddress(lower, lowerRow); }
        if (addUpper) { AddAddress(upper, upperRow); }
        if (horizontalSameSideDate1904)
        {
            warning = condition.Operator == "notBetween"
                ? "This Calc 1904 DATE exclusion interval keeps both same-side bounds editable. Excel's validation decisions after edits to the rule or its bounds have not been qualified."
                : "This Calc 1904 DATE inclusion interval keeps both same-side bounds editable. Excel's validation decisions after edits to the rule or its bounds have not been qualified.";
        }
        else if (defaultSameSideDate)
        {
            warning = "This Calc DATE validation keeps both same-side bounds editable. Excel's validation decisions after edits to the rule or its bounds have not been qualified.";
        }
        else if (verticalStraddle)
        {
            warning = "This Calc " + condition.Type.ToUpperInvariant()
                + " validation keeps the bounds above and below the group editable. Excel's validation decisions after edits to the rule or its bounds have not been qualified.";
        }
        return (lowerFormula, upperFormula);

        void AddAddress(TemporalAddress address, int row)
        {
            Retain(128);
            (temporalAddresses ??= []).Add(address, row);
            (temporalAddressRows ??= []).Add(address);
        }
    }

    private static (string Lower, string Upper) SortedTemporalBounds(string left, string right,
        string recipient, string operation, bool rejectInputErrors)
    {
        var zero = rejectInputErrors ? $"IFERROR({recipient},0)" : recipient;
        var text = operation == "between" ? $"--({zero}=0)" : recipient;
        // Inspect type before arithmetic. A physical empty reference must contribute zero to MIN/MAX.
        var conditional = $"IF(ISTEXT({left})+ISTEXT({right}),{text},";
        var numbers = $"({TemporalNumericValue(left)},{TemporalNumericValue(right)}))";
        return (conditional + "MIN" + numbers, conditional + "MAX" + numbers);
    }

    private static string TemporalNumericValue(string bound) => $"IFERROR(0+{bound},0)";

    private static string LogicalTemporalExclusionUpperBound(string left, string right, string recipient)
    {
        var first = TemporalNumericValue(left);
        var second = TemporalNumericValue(right);
        // Keep relative endpoint evaluation at the rule's cell. The signs differ
        // or include zero exactly when the Boolean's numeric value is in the interval.
        var within = $"IF(ISLOGICAL({recipient}),SIGN({first}-{recipient})*SIGN({second}-{recipient})<=0,0)";
        return $"IF(ISTEXT({left})+ISTEXT({right})+{within},{recipient},MAX({first},{second}))";
    }

    private static string BlankRelativeTimeUpperBound(string relative, string foreign, string recipient)
    {
        // Excel can reject FALSE at a zero endpoint. Preserve the native
        // Boolean comparison only for a physically blank relative reference.
        var useLogical = $"IF(ISLOGICAL({recipient}),NOT({recipient})*ISBLANK({relative})*ISNUMBER({foreign}),0)";
        var numbers = $"MAX({TemporalNumericValue(relative)},{TemporalNumericValue(foreign)})";
        return $"IF(ISTEXT({relative})+ISTEXT({foreign}),--(IFERROR({recipient},0)=0),IF({useLogical},{recipient},{numbers}))";
    }

    private static bool FitsGroupedTemporalRange(string type, LocalValidationOperand first, ValidationRange binding)
    {
        if (first.Offset.Row != 0)
        {
            var height = binding.LastRow - binding.FirstRow;
            return height > 0 && (first.Offset.Row < 0 || first.Offset.Row > height);
        }
        if (binding.FirstColumn < binding.LastColumn) { return binding.Rule.AllowEmpty || type == "date"; }
        return type == "time" && binding.FirstRow < binding.LastRow;
    }

    private static string TemporalAddressName(int row)
    {
        // A dotted name belongs to the existing generated namespace. Authored identifiers
        // cannot contain dots. Five base-36 digits cover the worksheet row limit at 14 characters.
        const string prefix = "_OdsOox.T";
        const string digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        Span<char> name = stackalloc char[prefix.Length + 5];
        prefix.AsSpan().CopyTo(name);
        for (var index = name.Length - 1; index >= prefix.Length; index--)
        {
            name[index] = digits[row % digits.Length];
            row /= digits.Length;
        }
        return new(name);
    }

    public (string Lower, string Upper)? DirectOwnerTimeIntervalBounds(ValidationCondition condition, ValidationRange binding, string sheet)
    {
        var firstOwnerRow = condition.FixedTimeIntervalFirstOwnerBoundRow;
        var lastOwnerRow = condition.FixedTimeIntervalLastOwnerBoundRow;
        var straddles = firstOwnerRow < binding.FirstRow && lastOwnerRow > binding.LastRow;
        if (firstOwnerRow <= 0
            || (firstOwnerRow >= binding.FirstRow && firstOwnerRow <= binding.LastRow)
            || (lastOwnerRow >= binding.FirstRow && lastOwnerRow <= binding.LastRow)
            || (straddles && condition.Operator != "between")
            || binding.FirstRow == binding.LastRow || binding.FirstColumn != binding.LastColumn
            || !string.Equals(condition.FixedTimeIntervalRecipient, sheet, StringComparison.OrdinalIgnoreCase)
            || FixedTimeIntervalEndpoints(condition) is not { } pair
            || pair.Lower.Length + 1 > 255 || pair.Upper.Length + 1 > 255)
        {
            return null;
        }
        // Keep the native rule's endpoint references through a cell deletion.
        // Projecting an invalid endpoint to zero can change the live decision before reopen.
        return pair;
    }

    private static (string Lower, string Upper)? FixedTimeIntervalEndpoints(ValidationCondition condition)
        => condition.First is ReferencedValidationOperand { Source: ReferencedValidationSource { Expression: { } first } }
            && condition.Second is ReferencedValidationOperand { Source: ReferencedValidationSource { Expression: { } second } }
            && !string.Equals(first, second, StringComparison.Ordinal) ? (first, second) : null;

    public (string Lower, string Upper)? FixedTimeIntervalBounds(ValidationCondition condition, ValidationRange binding, string sheet)
    {
        if (binding.FirstRow == binding.LastRow || condition.FixedTimeIntervalLastOwnerBoundRow != 0
            || !string.Equals(condition.FixedTimeIntervalRecipient, sheet, StringComparison.OrdinalIgnoreCase)
            || FixedTimeIntervalEndpoints(condition) is not { } endpoints)
        {
            return null;
        }
        var (first, second) = endpoints;
        var pair = string.CompareOrdinal(first, second) < 0 ? (first, second) : (second, first);
        var row = fixedTimeIntervals?.GetValueOrDefault(pair) ?? 0;
        if (row == 0)
        {
            row = (fixedTimeIntervalRows?.Count ?? 0) + 1;
            if (row > SourceRows) { return null; }
            Retain(128 + first.Length + second.Length);
            temporalSheet ??= ReserveTemporalSheetName();
            (fixedTimeIntervals ??= []).Add(pair, row);
            (fixedTimeIntervalRows ??= []).Add(pair);
        }

        // Stable helper cells preserve the surviving value after either source reference is deleted.
        var text = FixedTimeIntervalName(row, "T");
        var reject = condition.Operator == "between" ? $"--(IFERROR({GroupValidationCell},0)=0)" : GroupValidationCell;
        var gate = $"IF({text},{reject},";
        return (gate + FixedTimeIntervalName(row, "L") + ")", gate + FixedTimeIntervalName(row, "H") + ")");
    }

    private static string FixedTimeIntervalName(int row, string role)
        => TemporalAddressName(row) + role;

    private IEnumerable<DefinedFormula> TemporalAddressNames()
    {
        if (temporalSheet is not { } sheet) { yield break; }
        var prefix = OpenFormula.QuoteSheet(sheet) + "!";
        for (var index = 0; index < (temporalAddressRows?.Count ?? 0); index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var row = index + 1;
            yield return new(TemporalAddressName(row), null, prefix + "$C$" + row.ToString(CultureInfo.InvariantCulture));
        }
        for (var index = 0; index < (fixedTimeIntervalRows?.Count ?? 0); index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var row = index + 1;
            var suffix = row.ToString(CultureInfo.InvariantCulture);
            yield return new(FixedTimeIntervalName(row, "L"), null, prefix + "$D$" + suffix);
            yield return new(FixedTimeIntervalName(row, "H"), null, prefix + "$E$" + suffix);
            yield return new(FixedTimeIntervalName(row, "T"), null, prefix + "$F$" + suffix);
        }
    }

    private string ReserveTemporalSheetName()
    {
        for (var candidate = 1; ; candidate++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var name = candidate == 1 ? TemporalSheetPrefix : TemporalSheetPrefix + candidate.ToString(CultureInfo.InvariantCulture);
            if (!workbook.HasReference(name) && formulas.ValidationSourceSheet(name) is null) { return name; }
        }
    }

    private void PlanTemporalTrackerSheet()
    {
        if (temporalSheet is not { } name) { return; }
        var count = Math.Max(typedVectorRows, Math.Max(Math.Max(temporalRows?.Count ?? 0, temporalAddressRows?.Count ?? 0), fixedTimeIntervalRows?.Count ?? 0));
        if (count == 0) { return; }
        // A reference discovered during emission must never bind to our helper.
        if (workbook.HasReference(name))
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.InvalidSheetName,
                "A temporal validation helper would capture an authored worksheet reference.");
        }
        sourceSheets.Add(new(workbook.Add(name), 0, count - 1, ValidationSourceKind.TemporalTrackers));
    }

    private async Task<int> WriteTemporalTrackersAsync(XmlWriter writer, GeneratedSheetIndices? indices)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var axisCount = temporalRows?.Count ?? 0;
        var addressCount = temporalAddressRows?.Count ?? 0;
        var intervalCount = fixedTimeIntervalRows?.Count ?? 0;
        var rowCount = Math.Max(typedVectorRows, Math.Max(Math.Max(axisCount, addressCount), intervalCount));
        for (var i = 0; i < rowCount; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var row = (i + 1).ToString(CultureInfo.InvariantCulture);
            await writer.WriteStartElementAsync(null, "row", main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, row).ConfigureAwait(false);
            if (i < axisCount && temporalRows is { } rows)
            {
                var axis = rows[i];
                var sheet = OpenFormula.QuoteSheet(workbook.Names[axis.Sheet]);
                var anchor = axis.FixedRow ? "$A$" + axis.Axis.ToString(CultureInfo.InvariantCulture)
                    : "$" + XlsxWriter.ColumnName(axis.Axis) + "$1";
                var function = axis.FixedRow ? "ROW" : "COLUMN";
                await WriteCell("A" + row, null, $"{function}({sheet}!{anchor})", axis.Axis.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            }
            if (indices is not null) { await indices.WriteCellAsync(writer, i + 1).ConfigureAwait(false); }
            // Column B belongs to the generated worksheet indices.
            if (i < addressCount && temporalAddressRows is { } addresses)
            {
                var address = addresses[i];
                var sheet = OpenFormula.QuoteSheet(workbook.Names[address.Sheet]);
                var caller = Absolute(sheet, address.CallerRow, address.CallerColumn);
                var endpoint = Absolute(sheet, address.Row, address.Column);
                var formula = $"\"R[\"&(ROW({endpoint})-ROW({caller}))&\"]C[\"&(COLUMN({endpoint})-COLUMN({caller}))&\"]\"";
                var cached = string.Create(CultureInfo.InvariantCulture, $"R[{address.Row - address.CallerRow}]C[{address.Column - address.CallerColumn}]");
                await WriteCell("C" + row, "str", formula, cached).ConfigureAwait(false);
            }
            if (i < intervalCount && fixedTimeIntervalRows is { } intervals)
            {
                var (first, second) = intervals[i];
                var values = $"IFERROR(0+{first},0),IFERROR(0+{second},0)";
                await WriteCell("D" + row, null, $"MIN({values})", "0").ConfigureAwait(false);
                await WriteCell("E" + row, null, $"MAX({values})", "0").ConfigureAwait(false);
                await WriteCell("F" + row, null, $"ISTEXT({first})+ISTEXT({second})", "0").ConfigureAwait(false);
            }
            if (i < typedVectorRows) { await WriteTypedVectorCellsAsync(writer, i + 1, row).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        return rowCount;

        async Task WriteCell(string address, string? type, string formula, string cached)
        {
            await writer.WriteStartElementAsync(null, "c", main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
            if (type is not null) { await writer.WriteAttributeStringAsync(null, "t", null, type).ConfigureAwait(false); }
            await writer.WriteStartElementAsync(null, "f", main).ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, formula).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteElementStringAsync(null, "v", main, cached).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }

        static string Absolute(string sheet, int row, int column) => sheet + "!$" + XlsxWriter.ColumnName(column) + "$"
            + row.ToString(CultureInfo.InvariantCulture);
    }
}
