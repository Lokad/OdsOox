using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal abstract record ValidationOperand;
internal sealed record InlineValidationOperand(string Value) : ValidationOperand;
internal sealed record LocalValidationOperand(OpenFormula.LocalValidationOffset Offset, string? TemporalOwner) : ValidationOperand;
internal sealed record ClockValidationOperand(string Clock, char Operator, OpenFormula.LocalValidationOffset Offset) : ValidationOperand;
internal sealed record ReferencedValidationOperand(ValidationSource Source) : ValidationOperand
{
    public ValidationSource ResolvedSource => Source is ReferencedValidationSource { SharedOffsetSource: { } shared } ? shared : Source;
}
internal sealed record ValidationCondition(string Type, string Operator, ValidationOperand? First, ValidationOperand? Second)
{
    public OpenFormula.LocalValidationBase? GroupedTemporalOrigin { get; init; }
    public OpenFormula.LocalValidationBase? MixedAxisTimeOrigin { get; init; }
    public bool UseCallerDate1904BlankGuard { get; init; }
    public bool UseGroupedDate1904BlankGuard { get; init; }
    public bool UseRecipientDate1904 { get; init; }
    public bool UseLaterRowDate1904 { get; init; }
    public bool UseBlankAllowedLaterRowDate1904 { get; init; }
    public bool UseSortedAdjacentForeignDate1904 { get; init; }
    public bool UseDefaultForeignRecipientDate { get; init; }
    public bool UseForeignRecipientTime { get; init; }
    public bool UseDefaultDateAbsolutePairBlankGuard { get; init; }
    public string? FixedTimeIntervalRecipient { get; init; }
    public int FixedTimeIntervalFirstOwnerBoundRow { get; init; }
    public int FixedTimeIntervalLastOwnerBoundRow { get; init; }
    public bool FixedTimeIntervalSpansWorksheets { get; init; }
    public bool WarnOnRelativeDate1904Fallback { get; init; }
}
internal sealed record ValidationMessage(bool Display, string Title, string Text, string Style);
internal sealed record ValidationRule(ValidationCondition? Condition, bool AllowEmpty, ValidationMessage? Help, ValidationMessage? Error, bool ShowList)
{
    public bool RequiresFixedProjection { get; init; }
    public TypedForeignValidationVector? TypedForeignVector { get; init; }
}

// Definitions precede tables in ODF. Native references remain live; source cells
// are not evaluated or snapshotted into replacement criteria or lists.
internal sealed partial class SpreadsheetValidations(SpreadsheetFormulas formulas, SheetNames workbook, SpreadsheetFilters filters,
    bool calcProducer, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Table = OdfPackage.Table;
    private const string Text = OdfPackage.Text;
    private readonly Dictionary<string, ValidationRule> rules = new(StringComparer.Ordinal);
    private IMemoryReservation? reservation;
    private long characters;
    private bool hasUntrackedDateIntervalRowOffset;
    private bool hasPossiblyBoundUntrackedDateIntervalRowOffset;
    private bool hasBoundLaterRowDateInterval;
    private bool hasOtherBoundDateIntervalRowOffset;
    private bool hasUntrackedMixedTimeInterval;
    private bool hasUnfixedDefaultDateInterval;
    private bool hasUntrackedDefaultDateInterval;

    public bool CanUseDefaultDateAbsolutePairBlankGuard => !hasUnfixedDefaultDateInterval;

    public ValidationRule Resolve(string name)
    {
        if (!rules.TryGetValue(name, out var rule)) { context.Invalid("A cell names an undefined content validation."); }
        CompleteReferences();
        return rule;
    }

    public bool TryUseNativeValues(ValidationCondition condition)
    {
        if (!Ready(condition.First) || !Ready(condition.Second)) { return false; }
        if (condition.Type != "none")
        { formulas.UseValidationValues(); }
        return true;

        static bool Ready(ValidationOperand? operand) => operand is not ReferencedValidationOperand { ResolvedSource: ReferencedValidationSource { Expression: null } };
    }

    public async Task ReadAsync(XmlPart xml)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { context.Invalid("The content-validation collection must contain a definition."); }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth)
            {
                filters.ReleaseDateValidationNames();
                return;
            }
            if (xml.Is(Table, "content-validation") && xml.Reader.Depth == depth + 1)
            { await ReadRuleAsync(xml).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { context.Unsupported("This content-validation definition is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("Unexpected text outside a content-validation definition."); }
        }
    }

    private async Task ReadRuleAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        var name = reader.GetAttribute("name", Table);
        if (name is null) { context.Invalid("A content validation requires a name."); }
        if (rules.ContainsKey(name)) { context.Invalid("A content-validation name is duplicated."); }
        var source = reader.GetAttribute("condition", Table);
        var basis = reader.GetAttribute("base-cell-address", Table);
        using var scratch = context.Reserve(budget, checked(65536 + (name.Length + (long)(source?.Length ?? 0) + (basis?.Length ?? 0)) * 8));
        var allowEmpty = Boolean(reader.GetAttribute("allow-empty-cell", Table), true);
        var displayList = reader.GetAttribute("display-list", Table)?.Trim();
        var condition = Compile(name, source, basis, reader, allowEmpty, displayList);
        var typedForeignVector = calcProducer && allowEmpty && displayList == "no" && !formulas.UsesR1C1StringReferences
            && IsDirectTypedListCondition(source);
        // Calc writes "no" for a hidden dropdown, including in its ODF 1.3 save.
        var requiresFixedProjection = false;
        if (displayList == "none" && allowEmpty && condition?.First is ReferencedValidationOperand
            { Source: ReferencedValidationSource { FixedNamedRange: { ChainedWorkbookAlias: true } namedChain } })
        {
            requiresFixedProjection = CanSeparateForeignEmptySlots(namedChain.FixedSourceSheet);
        }
        else if (displayList == "no" && calcProducer && condition is
            { Type: "list", First: ReferencedValidationOperand { Source: ReferencedValidationSource reference } })
        {
            requiresFixedProjection = reference is { FixedRectangularList: true, RectangularList: { } rectangle }
                && FitsFixedProjection(ListAxis.Columns(rectangle).At(1).Length, ListAxis.Rows(rectangle).At(1).Length)
                && (!allowEmpty || CanSeparateForeignEmptySlots(rectangle.Sheet))
                || allowEmpty && reference.FixedNamedRange is { } named
                    && named.Cells <= (named.Vector ? FixedVectorReserve : FixedProjectionReserve)
                    && CanSeparateForeignEmptySlots(named.FixedSourceSheet);
            if (requiresFixedProjection || reference.HiddenCallerBand is not null
                || reference.ListRange is { IsVector: true, HasRelativeAxes: false, Sheet: { } sourceSheet,
                    First: { Row: > 0, Column: > 0 }, Last: { Row: > 0, Column: > 0 } }
                && formulas.ValidationSourceSheet(sourceSheet) is not null
                || !allowEmpty && (reference is { Kind: ValidationFormulaKind.ListReference, Scoped: true, Expression: { } identifier }
                    && formulas.IsUnshadowedFixedValidationVector(identifier, reference.Basis)
                    || reference.FixedNamedRange is { LocalProjectionBox: false, Cells: <= FixedProjectionReserve }))
            { displayList = "none"; }
        }
        if (displayList is not (null or "none" or "unsorted" or "sort-ascending")) { context.Invalid("The validation list-display mode is invalid."); }
        if (condition?.Type == "list" && displayList == "sort-ascending"
            && condition.First is not ReferencedValidationOperand { Source: ReferencedValidationSource { IsDirectSingleCellList: true } })
        {
            if (condition.First is not ReferencedValidationOperand
                    { Source: ReferencedValidationSource
                        { Kind: ValidationFormulaKind.ListReference, Scoped: true, Expression: { } singleName, Basis: var sheet } }
                || !formulas.BindSortedValidationCell(singleName, sheet, out var worksheetLocal))
            { context.Unsupported("Sorted validation-list presentation is not mapped; original list order is retained."); }
            else if (worksheetLocal)
            { context.Unsupported("A worksheet-local sorted list retains its single-cell binding. Calc can accept numeric zero and existing errors with a blank source cell where Excel rejects them. Calc can remove worksheet qualifiers on XLSX save, causing Excel to reject valid choices after reopening."); }
        }
        xml.CheckAttributes((Table, "name"), (Table, "condition"), (Table, "base-cell-address"),
            (Table, "allow-empty-cell"), (Table, "display-list"));
        ValidationMessage? help = null; ValidationMessage? error = null;
        var depth = reader.Depth;
        if (!reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                if (reader.Depth == depth + 1 && (xml.Is(Table, "help-message") || xml.Is(Table, "error-message")))
                {
                    var isError = xml.Is(Table, "error-message");
                    if (isError ? error is not null : help is not null) { context.Invalid("A validation message is duplicated."); }
                    var message = await ReadMessageAsync(xml, isError).ConfigureAwait(false);
                    if (isError) { error = message; } else { help = message; }
                }
                else if (reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("Validation macros and other unmapped rule content are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { context.Invalid("Unexpected text outside a validation message."); }
            }
        }
        Retain(name.Length + (long)OperandLength(condition?.First) + OperandLength(condition?.Second));
        rules.Add(name, new(condition, allowEmpty, help, error, displayList != "none")
        {
            RequiresFixedProjection = requiresFixedProjection,
            TypedForeignVector = typedForeignVector && error is { Display: true, Style: "stop" }
                ? ReadTypedForeignVector(condition, basis) : null
        });

        bool CanSeparateForeignEmptySlots(string? sourceSheet)
            => sourceSheet is not null && !formulas.UsesR1C1StringReferences
                && basis is not null && OpenFormula.ReadNameAliasBasis(basis) is { } recipient
                && !string.Equals(sourceSheet, recipient, StringComparison.OrdinalIgnoreCase);

        static int OperandLength(ValidationOperand? operand) => operand switch
        {
            InlineValidationOperand inline => inline.Value.Length,
            ClockValidationOperand clock => clock.Clock.Length,
            _ => 0
        };
    }

    private ValidationCondition? Compile(string name, string? source, string? basis, XmlReader reader, bool allowEmpty, string? displayList)
    {
        if (string.IsNullOrWhiteSpace(source)) { return new("none", "between", null, null); }
        var expression = source.AsSpan().Trim();
        var colon = expression.IndexOf(':');
        var opening = expression.IndexOf('(');
        if (colon >= 0 && (opening < 0 || colon < opening))
        {
            if (reader.LookupNamespace(expression[..colon].ToString()) != OpenFormula.Namespace) { return Unsupported(); }
            expression = expression[(colon + 1)..].Trim();
        }
        if (SpreadsheetConditionSyntax.Take(ref expression, ListCondition))
        {
            return CompileList(expression, basis, allowEmpty, calcProducer && displayList == "no",
                calcProducer && displayList == "none" && allowEmpty);
        }
        if (SpreadsheetConditionSyntax.Take(ref expression, "is-true-formula("))
        {
            if (!expression.EndsWith(")", StringComparison.Ordinal) || expression[..^1].Trim().IsEmpty)
            { context.Invalid("A custom validation requires one complete expression."); }
            if (BoundsSeparator(expression[..^1], true, out _) >= 0) { context.Invalid("A custom validation requires exactly one expression."); }
            var reference = CompileReference(expression[..^1], basis, ValidationFormulaKind.ScalarExpression, allowEmpty);
            return reference is null ? null : new("custom", "between", new ReferencedValidationOperand(reference), null);
        }
        var type = "textLength";
        if (SpreadsheetConditionSyntax.Take(ref expression, "cell-content-is-whole-number()")) { type = "whole"; }
        else if (SpreadsheetConditionSyntax.Take(ref expression, "cell-content-is-decimal-number()")) { type = "decimal"; }
        else if (SpreadsheetConditionSyntax.Take(ref expression, "cell-content-is-date()")) { type = "date"; }
        else if (SpreadsheetConditionSyntax.Take(ref expression, "cell-content-is-time()")) { type = "time"; }
        if (type != "textLength")
        {
            if (!expression.StartsWith("and", StringComparison.Ordinal) || expression.Length <= 3 || !char.IsWhiteSpace(expression[3])) { return Unsupported(); }
            expression = expression[3..].TrimStart();
        }
        var stem = type == "textLength" ? "cell-content-text-length" : "cell-content";
        var date1904 = type == "date" && formulas.Date1904;
        OpenFormula.LocalValidationBase? localOrigin = null;
        var op = SpreadsheetConditionSyntax.ReadOperator(ref expression, stem);
        if (op is null) { return Unsupported(); }
        ReadOnlySpan<char> first;
        ReadOnlySpan<char> second = [];
        if (op is not ("between" or "notBetween"))
        {
            first = expression.Trim();
            _ = BoundsSeparator(first, false, out var junction);
            if (junction) { return Unsupported(); }
            // The preserved 1904 calendar has a real first day at serial zero.
            var epochDay = date1904 && TryNumber(first, out var serial) && serial is >= 0 and < 1
                && FitsDateLength(first.Length, !allowEmpty);
            var value = epochDay ? new InlineValidationOperand(first.ToString()) : Operand(first);
            if (value is null) { return null; }
            var callerBlankGuard = date1904
                && (FitsDateLiteral(first, value, !allowEmpty) || AbsoluteOperandCell(first, value) is not null);
            var warnOnRelativeFallback = false;
            if (date1904 && !callerBlankGuard && basis is not null
                && value is ReferencedValidationOperand
                    { Source: ReferencedValidationSource { Kind: ValidationFormulaKind.CellReference, Scoped: false, Expression: not null } reference }
                && IsBracketedValidationReference(first)
                && OpenFormula.RelativeValidationDateAtBase(first[1..^1].ToString(), basis) is { } dateLocation)
            {
                warnOnRelativeFallback = op == "greaterThanOrEqual";
                if (calcProducer && (!dateLocation.FixedRow || !dateLocation.FixedColumn)
                    && formulas.ValidationSourceSheet(dateLocation.Basis.Sheet) is { } canonicalOwner)
                {
                    Retain(128 + canonicalOwner.Length);
                    reference.RelativeDate = new(dateLocation with { Basis = dateLocation.Basis with { Sheet = canonicalOwner } });
                }
            }
            return new(type, op, value, null)
            {
                UseCallerDate1904BlankGuard = callerBlankGuard,
                WarnOnRelativeDate1904Fallback = warnOnRelativeFallback
            };
        }
        var comma = BoundsSeparator(expression, false, out _);
        if (comma < 0 || !expression.EndsWith(")", StringComparison.Ordinal)) { return Unsupported(); }
        first = expression[..comma].Trim(); second = expression[(comma + 1)..^1].Trim();
        if (date1904)
        {
            var firstDateLiteral = TryPresentDateIntervalLiteral(first, out var firstSerial);
            var secondDateLiteral = TryPresentDateIntervalLiteral(second, out var secondSerial);
            if (firstDateLiteral && secondDateLiteral && Math.Min(firstSerial, secondSerial) < 1)
            {
                var literalLower = first;
                var literalUpper = second;
                if (firstSerial > secondSerial)
                {
                    literalLower = second;
                    literalUpper = first;
                }
                if (FitsDateLength(literalLower.Length, !allowEmpty) && FitsDateLength(literalUpper.Length, false))
                {
                    return FirstDayInterval(new InlineValidationOperand(literalLower.ToString()),
                        new InlineValidationOperand(literalUpper.ToString()));
                }
            }
            // Keep the order when a bound is live. It can cross the literal after an edit.
            if (firstDateLiteral && firstSerial < 1 && FitsDateLength(first.Length, true)
                && AbsoluteCell(second) is not null)
            {
                return FirstDayInterval(new InlineValidationOperand(first.ToString()), Operand(second));
            }
            if (secondDateLiteral && secondSerial < 1 && FitsDateLength(second.Length, allowEmpty)
                && AbsoluteCell(first) is not null)
            {
                return FirstDayInterval(Operand(first), new InlineValidationOperand(second.ToString()));
            }
        }
        var lower = Operand(first); if (lower is null) { return null; }
        var upper = Operand(second); if (upper is null) { return null; }
        var calcA1 = calcProducer && !formulas.UsesR1C1StringReferences;
        var defaultDate = type == "date" && calcA1 && formulas.DateCalendarSupported;
        var trackForeignTime = type == "time" && calcA1 && (formulas.DateCalendarSupported || formulas.Date1904);
        var lowerCell = date1904 || defaultDate || trackForeignTime ? AbsoluteOperandCell(first, lower) : null;
        var upperCell = date1904 || defaultDate || trackForeignTime ? AbsoluteOperandCell(second, upper) : null;
        var lowerOwner = lowerCell?.Sheet;
        var upperOwner = upperCell?.Sheet;
        var absoluteLower = lowerCell is not null;
        var absoluteUpper = upperCell is not null;
        var fixedTimeRecipient = trackForeignTime && basis is not null && OpenFormula.ReadNameAliasBasis(basis) is { } timeBasis
            && formulas.ValidationSourceSheet(timeBasis) is { } timeRecipient && absoluteLower && absoluteUpper
            ? timeRecipient : null;
        var lowerOwnerRow = fixedTimeRecipient is null ? 0 : OwnerBoundRow(lowerCell, fixedTimeRecipient);
        var upperOwnerRow = fixedTimeRecipient is null ? 0 : OwnerBoundRow(upperCell, fixedTimeRecipient);
        var relativeBound = absoluteLower ? upper : absoluteUpper ? lower : null;
        var foreignGroup = !allowEmpty && localOrigin is { } relativeOrigin && relativeBound is LocalValidationOperand
            { Offset: { FixedRow: false, FixedColumn: false, Row: 0, Column: not 0 } }
            && !string.Equals(lowerOwner ?? upperOwner, relativeOrigin.Sheet, StringComparison.OrdinalIgnoreCase);
        var earlierForeignDate = date1904 && calcA1 && !allowEmpty
            && localOrigin is { Row: > 1, Column: > 1 } earlierOrigin
            && relativeBound is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Row: < 0 } earlier }
            && earlierOrigin.Row + earlier.Row > 0
            && earlierOrigin.Column + earlier.Column is >= 1 and <= SheetGeometry.MaxColumns
            && !string.Equals(lowerOwner ?? upperOwner, earlierOrigin.Sheet, StringComparison.OrdinalIgnoreCase);
        var laterForeignDate = date1904 && calcA1 && (op is "between" or "notBetween")
            && localOrigin is { Row: > 1, Column: > 1 } laterOrigin
            && relativeBound is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Row: > 0 } later }
            && laterOrigin.Row + later.Row <= SheetGeometry.MaxRows
            && laterOrigin.Column + later.Column is >= 1 and <= SheetGeometry.MaxColumns
            && !string.Equals(lowerOwner ?? upperOwner, laterOrigin.Sheet, StringComparison.OrdinalIgnoreCase);
        var blankAllowedLaterDate = laterForeignDate && allowEmpty && op == "between"
            && relativeBound is LocalValidationOperand
                { Offset: { Row: 1 or 2, Column: 2 or -2 } or { Row: 2, Column: 1 } };
        laterForeignDate &= !allowEmpty;
        var recipientDate = date1904 && calcProducer && (IsSameRowDateNeighbor(relativeBound) || foreignGroup || earlierForeignDate || laterForeignDate);
        var defaultForeignRecipientDate = !date1904 && defaultDate && foreignGroup;
        var foreignRecipientTime = trackForeignTime && foreignGroup;
        // An edited Calc resave can move a legacy interval's caller when generated singleton bindings coexist.
        if (trackForeignTime && relativeBound is LocalValidationOperand timeBound)
        {
            hasUntrackedMixedTimeInterval |= !foreignRecipientTime || timeBound.Offset.Column is not (-1 or 1);
        }
        if (date1904 && calcProducer && relativeBound is LocalValidationOperand
            { Offset: { FixedRow: false, FixedColumn: false, Row: not 0 } })
        {
            var unused = filters.IsUnusedDateValidation(name);
            if (!earlierForeignDate)
            {
                hasUntrackedDateIntervalRowOffset = true;
                hasPossiblyBoundUntrackedDateIntervalRowOffset |= !unused;
            }
            if (!unused)
            {
                // A competing row-offset interval could stay on the ordinary mapping after a copy.
                if ((laterForeignDate || blankAllowedLaterDate) && filters.IsSingletonDateValidation(name) && !hasBoundLaterRowDateInterval)
                { hasBoundLaterRowDateInterval = true; }
                else { hasOtherBoundDateIntervalRowOffset = true; }
            }
        }
        var trackTemporal = type == "time" || type == "date" && formulas.DateCalendarSupported;
        var trackedDate1904 = date1904 && calcProducer && !formulas.UsesR1C1StringReferences
            && lower is LocalValidationOperand left && upper is LocalValidationOperand right
            && (IsOpposedSameRowTemporalInterval(left.Offset, right.Offset, op)
                || IsOpposedSameRowNotBetween(left.Offset, right.Offset, op)
                || IsSameSideRowTemporalPair(left.Offset, right.Offset)
                || op == "notBetween" && IsSameSideColumnTemporalPair(left.Offset, right.Offset));
        var groupedOrigin = (recipientDate || blankAllowedLaterDate || defaultForeignRecipientDate || foreignRecipientTime || trackedDate1904
            || IsDefaultCalendarOpposedDateNotBetween(type, op, lower, upper)
            || IsDefaultCalendarSameSideDate(type, lower, upper)
            || IsVerticalStraddle(type, lower, upper)
            || IsSameRowTimeInterval(type, op, lower, upper) || trackTemporal
            && IsGroupedTemporalTracker(lower, upper, op, allowEmpty, type == "time" || defaultDate))
            && localOrigin is { } location && formulas.ValidationSourceSheet(location.Sheet) is { } owner
            ? location with { Sheet = owner } : (OpenFormula.LocalValidationBase?)null;
        var mixedAxisOrigin = type == "time" && calcA1 && formulas.DateCalendarSupported
            && op == "between" && localOrigin is { } timeOrigin && IsMixedAxisTimeBetween(lower, upper, allowEmpty, timeOrigin) && formulas.ValidationSourceSheet(timeOrigin.Sheet) is { } axisOwner
            ? timeOrigin with { Sheet = axisOwner } : (OpenFormula.LocalValidationBase?)null;
        var groupedCallerGuard = date1904 && (absoluteLower && (absoluteUpper || FitsDateLiteral(second, upper, allowEmpty))
            || absoluteUpper && FitsDateLiteral(first, lower, true));
        // Calc can rebase another DATE interval after saving an edited copy.
        // Keep the existing mapping when either bound can depend on the caller.
        if (defaultDate && (!absoluteLower && !FitsDateLiteral(first, lower, false)
            || !absoluteUpper && !FitsDateLiteral(second, upper, false)))
        {
            hasUnfixedDefaultDateInterval = true;
            // Adding a singleton tracker can change how Calc rebases another relative interval on resave.
            hasUntrackedDefaultDateInterval |= !defaultForeignRecipientDate;
        }
        return new(type, op, lower, upper)
        {
            GroupedTemporalOrigin = groupedOrigin,
            MixedAxisTimeOrigin = mixedAxisOrigin,
            UseRecipientDate1904 = recipientDate,
            UseLaterRowDate1904 = laterForeignDate,
            UseBlankAllowedLaterRowDate1904 = blankAllowedLaterDate,
            UseSortedAdjacentForeignDate1904 = date1904 && calcA1 && foreignGroup && op == "notBetween",
            UseDefaultForeignRecipientDate = defaultForeignRecipientDate,
            UseForeignRecipientTime = foreignRecipientTime,
            UseDefaultDateAbsolutePairBlankGuard = defaultDate && absoluteLower && absoluteUpper,
            FixedTimeIntervalRecipient = fixedTimeRecipient,
            FixedTimeIntervalSpansWorksheets = fixedTimeRecipient is not null
                && !string.Equals(lowerOwner, upperOwner, StringComparison.OrdinalIgnoreCase),
            FixedTimeIntervalFirstOwnerBoundRow = lowerOwnerRow == 0 ? upperOwnerRow
                : upperOwnerRow == 0 ? lowerOwnerRow : Math.Min(lowerOwnerRow, upperOwnerRow),
            FixedTimeIntervalLastOwnerBoundRow = Math.Max(lowerOwnerRow, upperOwnerRow),
            UseGroupedDate1904BlankGuard = groupedCallerGuard,
            UseCallerDate1904BlankGuard = groupedCallerGuard || date1904 && !allowEmpty
                && FitsDateLiteral(second, upper, false) && FitsDateLiteral(first, lower, true)
        };

        ValidationCondition? FirstDayInterval(ValidationOperand? lower, ValidationOperand? upper)
            => lower is not null && upper is not null
                ? new(type, op, lower, upper) { UseCallerDate1904BlankGuard = true, UseGroupedDate1904BlankGuard = true }
                : null;

        static bool IsSameRowDateNeighbor(ValidationOperand? operand)
            => operand is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false, Row: 0, Column: -1 or 1 } };

        // Calc saves an omitted interval bound as bare zero. Signed midnight is distinguishable.
        bool TryPresentDateIntervalLiteral(ReadOnlySpan<char> source, out double value)
            => TryNumber(source, out value)
                && (value > 0 || source.SequenceEqual("+0") || source.SequenceEqual("-0"));

        bool FitsDateLiteral(ReadOnlySpan<char> source, ValidationOperand operand, bool guarded)
            => operand is InlineValidationOperand literal && TryNumber(source, out _)
                && FitsDateLength(literal.Value.Length, guarded);

        bool FitsDateLength(int length, bool guarded)
            => length <= 255 - (guarded ? CurrentValidationCell.Length
                + (allowEmpty ? "IF(ISBLANK(),0,)".Length : "IF(ISBLANK(),NA(),)".Length) : 0);

        (string Sheet, int Row)? AbsoluteOperandCell(ReadOnlySpan<char> source, ValidationOperand operand)
            => operand is ReferencedValidationOperand
                { Source: ReferencedValidationSource { Kind: ValidationFormulaKind.CellReference, Scoped: false, Expression: not null } }
                ? AbsoluteCell(source) : null;

        (string Sheet, int Row)? AbsoluteCell(ReadOnlySpan<char> source)
            => IsBracketedValidationReference(source) && source.IndexOf(':') < 0
                && OpenFormula.FixedLookupRange(source[1..^1].ToString(), out var owner).Bounds is { Rows: 1, Columns: 1 } bounds
                && owner is not null && formulas.ValidationSourceSheet(owner) is not null ? (owner, bounds.Top) : null;

        static int OwnerBoundRow((string Sheet, int Row)? point, string recipient)
            => point is { } cell && string.Equals(cell.Sheet, recipient, StringComparison.OrdinalIgnoreCase) ? cell.Row : 0;

        ValidationOperand? Operand(ReadOnlySpan<char> value)
        {
            var literal = TryNumber(value, out var number);
            // Calendar literals use the preserved workbook's native serial domain.
            if (literal && (type != "date" || number >= (formulas.Date1904 ? 1 : 61)))
            {
                Bound(value.Length, 255, "A validation operand exceeds the native formula bound.");
                return new InlineValidationOperand(value.ToString());
            }
            if (IsLocalValidationCell(value))
            {
                var local = ReadLocalValidationCell(value, basis, out var origin);
                if (local is not { } cell) { return null; }
                localOrigin = origin;
                return new LocalValidationOperand(cell, type is "date" or "time" && origin is { } declared
                    && IsTemporalTracker(op, cell) ? formulas.ValidationSourceSheet(declared.Sheet) : null);
            }
            var kind = type != "date" ? ValidationFormulaKind.ScalarExpression
                : literal || IsBracketedValidationReference(value) || !value.IsEmpty && value[0] == '"'
                    ? ValidationFormulaKind.CellReference : ValidationFormulaKind.DateExpression;
            if (type == "date" && TryClockDateOffset(value, out var clock, out var sign, out var offset))
            {
                if (offset.IsEmpty || TryNumber(offset, out _))
                {
                    var expression = formulas.CompileInlineValidationFormula(value.ToString());
                    if (expression is null) { return null; }
                    Bound(expression.Length, 255, "A validation operand exceeds the native formula bound.");
                    return new InlineValidationOperand(expression);
                }
                var bracketed = IsBracketedValidationReference(offset);
                if (IsLocalValidationCell(offset))
                {
                    var local = ReadLocalValidationCell(offset, basis, out _);
                    if (local is not { } cell) { return null; }
                    var expression = formulas.CompileInlineValidationFormula(clock.ToString());
                    return expression is not null ? new ClockValidationOperand(expression, sign, cell) : null;
                }
                if (bracketed || offset.Length <= 255 && formulas.IsValidationReferenceName(offset.ToString(), basis))
                { kind = ValidationFormulaKind.ScalarExpression; }
            }
            var reference = CompileReference(value, basis, kind);
            return reference is null ? null : new ReferencedValidationOperand(reference);
        }

        ValidationCondition? Unsupported()
        {
            context.Unsupported("This validation condition has no mapping. Supported kinds are lists, whole numbers, decimals, dates, times, text lengths and scalar custom formulas. Literal date bounds start at 61 (1900-03-01); the rule is omitted.");
            return null;
        }
    }

    private int BoundsSeparator(ReadOnlySpan<char> expression, bool singleExpression, out bool junction)
    {
        junction = false;
        var separator = -1; var reference = false; var quoted = false; var text = false; var depth = 0;
        for (var i = 0; i < expression.Length; i++)
        {
            if ((i & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
            var value = expression[i];
            if (!quoted && value == '"')
            {
                if (text && i + 1 < expression.Length && expression[i + 1] == '"') { i++; continue; }
                text = !text;
            }
            else if (!text && value == '\'')
            {
                if (quoted && i + 1 < expression.Length && expression[i + 1] == '\'') { i++; continue; }
                quoted = !quoted;
            }
            else if (!quoted && !text)
            {
                if (!reference && depth == 0 && i > 0 && char.IsWhiteSpace(expression[i - 1]))
                {
                    var rest = expression[i..];
                    var length = rest.StartsWith("or", StringComparison.Ordinal) ? 2 : rest.StartsWith("and", StringComparison.Ordinal) ? 3 : 0;
                    if (length != 0 && rest.Length > length && char.IsWhiteSpace(rest[length])) { junction = true; return -1; }
                }
                if (value == '[') { if (reference) { return -1; } reference = true; }
                else if (value == ']') { if (!reference) { return -1; } reference = false; }
                else if (!reference && value == '(') { depth++; }
                else if (!reference && value == ')')
                { if (depth == 0) { if (i != expression.Length - 1) { return -1; } } else { depth--; } }
                else if ((value == ',' || singleExpression && value == ';') && !reference && depth == 0)
                { if (singleExpression) { return i; } if (separator >= 0) { return -1; } separator = i; }
            }
        }
        return reference || quoted || text || depth != 0 ? -1 : separator;
    }

    private bool TryNumber(ReadOnlySpan<char> value, out double number)
    {
        number = default;
        return OdfLexical.SignedDecimal(value, context.CancellationToken) == DecimalSyntax.Valid && double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
    }

    private static bool TryClockDateOffset(ReadOnlySpan<char> value, out ReadOnlySpan<char> clock, out char sign, out ReadOnlySpan<char> offset)
    {
        clock = []; sign = default; offset = [];
        var opening = value.IndexOf('(');
        if (opening < 0 || !(value[..opening].Equals("TODAY", StringComparison.OrdinalIgnoreCase)
            || value[..opening].Equals("NOW", StringComparison.OrdinalIgnoreCase))) { return false; }
        var close = value.IndexOf(')');
        if (close <= opening || !value[(opening + 1)..close].Trim().IsEmpty) { return false; }
        clock = value[..(close + 1)];
        var suffix = value[(close + 1)..].Trim();
        if (suffix.IsEmpty) { return true; }
        if (suffix[0] is not ('+' or '-')) { return false; }
        sign = suffix[0];
        offset = suffix[1..].Trim();
        return !offset.IsEmpty;
    }

    private async Task<ValidationMessage> ReadMessageAsync(XmlPart xml, bool error)
    {
        var reader = xml.Reader;
        var display = Boolean(reader.GetAttribute("display", Table), false);
        var title = reader.GetAttribute("title", Table) ?? "";
        Bound(title.Length, 32, "A validation message title exceeds 32 UTF-16 code units.");
        var style = error ? reader.GetAttribute("message-type", Table)?.Trim() ?? "stop" : "stop";
        if (style is not ("stop" or "warning" or "information")) { context.Invalid("The validation error-message type is invalid."); }
        if (error) { xml.CheckAttributes((Table, "display"), (Table, "title"), (Table, "message-type")); }
        else { xml.CheckAttributes((Table, "display"), (Table, "title")); }
        using var buffer = new RowBuffer(budget, context);
        var text = new CellTextBuilder(buffer, context, 32767);
        // Office's base SpreadsheetML profile limits errors to 224, prompts to 255.
        var maximum = error ? 224 : 255;
        var depth = reader.Depth; var paragraphs = 0; int? paragraphDepth = null;
        if (!reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (reader.Depth == depth) { break; }
                    if (reader.Depth == paragraphDepth) { text.EndParagraph(); paragraphDepth = null; }
                }
                else if (xml.Is(Text, "p") && reader.Depth == depth + 1)
                {
                    xml.CheckAttributes();
                    if (paragraphs++ != 0) { text.Append("\n"); }
                    text.BeginParagraph();
                    if (!reader.IsEmptyElement) { paragraphDepth = reader.Depth; }
                }
                else if (paragraphDepth is not null && xml.Is(Text, "span")) { xml.CheckAttributes(); }
                else if (paragraphDepth is not null && (xml.Is(Text, "s") || xml.Is(Text, "tab") || xml.Is(Text, "line-break")))
                {
                    if (xml.Is(Text, "s"))
                    {
                        var value = reader.GetAttribute("c", Text);
                        var count = 1;
                        if (value is not null && (!int.TryParse(value.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out count) || count < 1))
                        { context.Invalid("A validation message space count is invalid."); }
                        Bound(count, maximum - text.Length, "A validation message exceeds its Office text bound.");
                        xml.CheckAttributes((Text, "c")); text.Spaces(count);
                    }
                    else { xml.CheckAttributes(); text.Append(xml.Is(Text, "tab") ? "\t" : "\n"); }
                    await EmptyAsync(xml).ConfigureAwait(false);
                }
                else if (reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("This validation-message content is omitted; XLSX messages retain plain text only."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    if (paragraphDepth is null)
                    {
                        if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a validation-message paragraph."); }
                    }
                    else
                    {
                        int count;
                        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                        { text.AppendCharacters(xml.TextChunk(count)); Bound(text.Length, maximum, "A validation message exceeds its Office text bound."); }
                    }
                }
                Bound(text.Length, maximum, "A validation message exceeds its Office text bound.");
            }
        }
        var content = text.RetainText();
        Retain(title.Length + content.Length);
        return new(display, title, content, style);
    }

    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("A validation whitespace element must be empty."); }
        }
    }

    private bool Boolean(string? value, bool fallback)
    {
        if (value is null) { return fallback; }
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var result)) { context.Invalid("A content-validation boolean is invalid."); }
        return result;
    }

    private void Retain(long count)
    {
        characters = checked(characters + count);
        // Definitions, dictionary capacity/copy overlap, strings and bounded output escapes.
        var required = checked(65536 + characters * 8 + retainedListEntries * 64 + (rules.Count + lists.Count + references.Count + 1L) * 1024);
        var bytes = checked((required + 65535) / 65536 * 65536);
        if (reservation is null) { reservation = context.Reserve(budget, bytes); }
        else { context.Grow(reservation, bytes); }
    }

    private void Bound(int length, int maximum, string message)
    {
        if (length > maximum) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message); }
    }

    public void Dispose() => reservation?.Dispose();
}
