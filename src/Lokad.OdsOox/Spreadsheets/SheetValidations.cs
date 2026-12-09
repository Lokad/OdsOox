using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct ValidationRange(int FirstColumn, int LastColumn, int FirstRow, int LastRow, ValidationRule Rule);

internal sealed class SheetValidations(SpreadsheetValidations definitions, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Extended = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private const string Excel = "http://schemas.microsoft.com/office/excel/2006/main";
    private readonly List<ValidationRange> ranges = [];
    private readonly Dictionary<(int First, int Last, ValidationRule Rule), int> lastRanges = [];
    private IMemoryReservation? reservation;
    private IMemoryReservation? preparedReservation;
    private List<BoundValidation>? prepared;
    private int extendedCount;
    private bool hasProjectedLists;
    private bool hasHiddenCallerRowBand;
    private bool hasCalcSameSideDateConflictBands;

    public void Add(string? name, int column, int columns, int row, int rows)
    {
        if (name is null) { return; }
        var rule = definitions.Resolve(name);
        if (rule.Condition is not { } condition || !definitions.TryUseNativeValues(condition))
        { context.Unsupported("The cell's content-validation rule is outside the supported validation profile and its binding is omitted."); return; }
        var key = (column, column + columns - 1, rule);
        var range = new ValidationRange(column, key.Item2, row, row + rows - 1, rule);
        if (!definitions.CanBind(condition, range)) { return; }
        hasCalcSameSideDateConflictBands = hasCalcSameSideDateConflictBands || definitions.CalcSameSideDateConflictBand(condition).HasValue;
        // The displayed-list deletion conflict is specific to bands following the caller's row.
        hasHiddenCallerRowBand = hasHiddenCallerRowBand || condition.First is ReferencedValidationOperand
            { Source: ReferencedValidationSource { HiddenCallerBand: not null, ListRange: { IsCallerRowBand: true } } };
        hasProjectedLists = hasProjectedLists || SpreadsheetValidations.ProjectedList(condition) is not null
            || condition.First is FilteredValidationList || rule.TypedForeignVector is not null;
        if (lastRanges.TryGetValue(key, out var previous) && ranges[previous].LastRow + 1 == row)
        {
            ranges[previous] = ranges[previous] with { LastRow = row + rows - 1 };
            return;
        }
        var bytes = checked((65536 + (ranges.Count + 1L) * 1024 + 65535) / 65536 * 65536);
        if (reservation is null) { reservation = context.Reserve(budget, bytes); }
        else { context.Grow(reservation, bytes); }
        lastRanges[key] = ranges.Count;
        ranges.Add(range);
    }

    public async Task WriteAsync(XmlWriter writer, string sheet, bool automaticCalculation)
    {
        if (ranges.Count == 0) { return; }
        var checkDateConflicts = automaticCalculation && hasCalcSameSideDateConflictBands;
        var dateOriginCount = 0;
        var shownCount = 0;
        if (checkDateConflicts || hasHiddenCallerRowBand)
        {
            foreach (var range in ranges)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (checkDateConflicts && SameSideDateOrigin(range, sheet).HasValue) { dateOriginCount++; }
                if (hasHiddenCallerRowBand && ShownCallerRowBand(range) is not null) { shownCount++; }
            }
        }
        using var dateBindingScratch = dateOriginCount == 0 ? null : context.Reserve(budget, checked(128 + 192L * dateOriginCount));
        var dateOrigins = dateOriginCount == 0 ? null : PrepareSameSideDateOrigins(sheet, dateOriginCount);
        using var bandScratch = shownCount == 0 ? null : context.Reserve(budget, checked(128 + 128L * shownCount));
        HashSet<ValidationListRange>? shownBands = null;
        if (shownCount > 0)
        {
            shownBands = new(shownCount);
            foreach (var range in ranges)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (ShownCallerRowBand(range) is { } band) { shownBands.Add(band); }
            }
        }
        if (!hasProjectedLists)
        {
            await StartListAsync(writer, ranges.Count, false).ConfigureAwait(false);
            foreach (var range in ranges)
            {
                await WriteRuleAsync(writer, new(range, null), sheet, automaticCalculation,
                    shownBands, HasSameSideDateConflict(range)).ConfigureAwait(false);
            }
        }
        else
        {
            var bindings = Prepare(sheet, automaticCalculation);
            if (bindings.Count == extendedCount)
            {
                if (extendedCount == 0) { ReleasePrepared(); }
                return;
            }
            await StartListAsync(writer, bindings.Count - extendedCount, false).ConfigureAwait(false);
            foreach (var binding in bindings)
            {
                if (!binding.UsesExtendedList)
                {
                    await WriteRuleAsync(writer, binding, sheet, automaticCalculation,
                        shownBands, HasSameSideDateConflict(binding.Range)).ConfigureAwait(false);
                }
            }
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        if (extendedCount == 0) { ReleasePrepared(); }

        bool HasSameSideDateConflict(ValidationRange range)
            => dateOrigins is not null && dateOrigins.TryGetValue(range.Rule, out var origin) && origin is null;
    }

    private SameSideDateBand? SameSideDateOrigin(ValidationRange range, string sheet)
        => range.Rule.Condition is { } condition
            && definitions.CalcSameSideDateConflictBand(condition) is { } date
            && date.Origin.Row == range.FirstRow && date.Origin.Column == range.FirstColumn
            && date.Origin.Sheet.Equals(sheet, StringComparison.OrdinalIgnoreCase)
                ? new(range, date.FirstOffset, date.SecondOffset) : null;

    private Dictionary<ValidationRule, SameSideDateBand?> PrepareSameSideDateOrigins(string sheet, int count)
    {
        var origins = new Dictionary<ValidationRule, SameSideDateBand?>(count);
        foreach (var range in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (SameSideDateOrigin(range, sheet) is { } origin) { origins.Add(range.Rule, origin); }
        }
        // A formatting split can leave other recipients of a rule outside its origin fragment.
        // Compare each fragment with that origin once. A null value records a conflict.
        foreach (var range in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (origins.TryGetValue(range.Rule, out var origin) && origin is { } band && band.Overlaps(range))
            { origins[range.Rule] = null; }
        }
        return origins;
    }

    private readonly record struct SameSideDateBand(ValidationRange Origin, int FirstOffset, int SecondOffset)
    {
        public bool Overlaps(ValidationRange range)
            => range != Origin && range.FirstRow <= Origin.LastRow && range.LastRow >= Origin.FirstRow
                && (Overlaps(range, FirstOffset) || Overlaps(range, SecondOffset));

        private bool Overlaps(ValidationRange range, int offset)
            => range.FirstColumn <= Origin.LastColumn + offset && range.LastColumn >= Origin.FirstColumn + offset;
    }

    public async Task WriteExtendedAsync(XmlWriter writer, string sheet)
    {
        if (extendedCount == 0 || prepared is not { } bindings) { return; }
        await writer.WriteStartElementAsync(null, "extLst", Main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "ext", Main).ConfigureAwait(false);
        // Match the native spelling. Excel ignores the all-uppercase URI.
        await writer.WriteAttributeStringAsync(null, "uri", null, "{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("xmlns", "x14", null, Extended).ConfigureAwait(false);
        await StartListAsync(writer, extendedCount, true).ConfigureAwait(false);
        foreach (var binding in bindings)
        {
            if (binding.UsesExtendedList) { await WriteRuleAsync(writer, binding, sheet, false, null, false).ConfigureAwait(false); }
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        ReleasePrepared();
    }

    private List<BoundValidation> Prepare(string sheet, bool automaticCalculation)
    {
        var scratch = context.Reserve(budget, checked(65536 + 128L * ranges.Count));
        preparedReservation = scratch;
        var bindings = new List<BoundValidation>(ranges.Count);
        prepared = bindings;
        var caller = context.Cell;
        try
        {
            foreach (var range in ranges)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var source = range.Rule.Condition is { } condition ? SpreadsheetValidations.ProjectedList(condition) : null;
                if (automaticCalculation && definitions.BindTypedForeignVector(range, sheet) is { } typedList)
                { Add(typedList); }
                else if (range.Rule.Condition?.First is FilteredValidationList filtered)
                {
                    if (definitions.BindFilteredValidationList(range, filtered, automaticCalculation) is { } binding) { Add(binding); }
                }
                else if (source?.FixedNamedRange is { } named)
                {
                    if (definitions.BindNamedFixedProjection(range, named, automaticCalculation) is { } binding) { Add(binding); }
                }
                else if (source?.RectangularList is { } rectangle)
                {
                    foreach (var binding in definitions.BindRectangularList(range, rectangle, sheet, automaticCalculation,
                        source.FixedRectangularList)) { Add(binding); }
                }
                else if (source is { HasRelativeProjection: true, ProjectedListRanges: { } relative })
                {
                    foreach (var binding in definitions.BindRelativeSelector(source, relative, range, sheet, automaticCalculation)) { Add(binding); }
                }
                else if (source?.ProjectedListRanges is not { } branches
                    || definitions.PrepareProjectedSelector(source, branches, range, sheet, automaticCalculation))
                { Add(new(range, null)); }
            }
        }
        finally { context.Cell = caller; }
        return bindings;

        void Add(BoundValidation binding)
        {
            // Excel caps the children of dataValidations even though the schema does not.
            if (bindings.Count >= 65_534)
            {
                context.Cell = XlsxWriter.Address(binding.Range.FirstColumn, binding.Range.FirstRow);
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    "Rectangular list bindings exceed the XLSX worksheet validation count.");
            }
            if (bindings.Count == bindings.Capacity)
            {
                var capacity = Math.Min(65_534, checked(bindings.Capacity * 2));
                context.Grow(scratch, checked(65536 + 128L * capacity));
                bindings.Capacity = capacity;
            }
            bindings.Add(binding);
            if (binding.UsesExtendedList) { extendedCount++; }
        }
    }

    private static async Task StartListAsync(XmlWriter writer, int count, bool extended)
    {
        await writer.WriteStartElementAsync(extended ? "x14" : null, "dataValidations", extended ? Extended : Main).ConfigureAwait(false);
        if (extended) { await writer.WriteAttributeStringAsync("xmlns", "xm", null, Excel).ConfigureAwait(false); }
        await writer.WriteAttributeStringAsync(null, "count", null, count.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
    }

    private static ValidationListRange? ShownCallerRowBand(ValidationRange range)
        => range.Rule is { ShowList: true, Condition.First: ReferencedValidationOperand
            { Source: ReferencedValidationSource { Kind: ValidationFormulaKind.ListReference, ListRange: { IsCallerRowBand: true } band } } }
            ? band : null;

    private async Task WriteRuleAsync(XmlWriter writer, BoundValidation binding, string sheet, bool automaticCalculation,
        HashSet<ValidationListRange>? shownBands, bool sameSideDateConflict)
    {
        var range = binding.Range;
        var extended = binding.UsesExtendedList;
        var prefix = extended ? "x14" : null;
        var ns = extended ? Extended : Main;
        context.CancellationToken.ThrowIfCancellationRequested();
        var rule = range.Rule;
        if (rule.Condition is not { } condition) { return; }
        var blankOnly = condition.Type == "none" && !rule.AllowEmpty;
        var dateInterval = SpreadsheetValidations.IsComputedDateInterval(condition);
        var type = blankOnly || dateInterval || binding.UsesTypedMembership ? "custom" : condition.Type;
        var typed = type is not ("none" or "list" or "custom");
        var referencedBound = condition.First is ReferencedValidationOperand or LocalValidationOperand
            || condition.Second is ReferencedValidationOperand or LocalValidationOperand;
        var directTime = automaticCalculation ? definitions.DirectOwnerTimeIntervalBounds(condition, range, sheet) : null;
        var blankAllowedDate = automaticCalculation ? definitions.BlankAllowedLaterDateBounds(condition, range, sheet) : null;
        var explicitBlank = blankAllowedDate is null && directTime is null && typed && (!rule.AllowEmpty || referencedBound);
        var blankBound = !rule.AllowEmpty ? "NA()" : condition.Operator switch
        { "notEqual" or "lessThan" or "notBetween" => "1", "greaterThan" => "-1", _ => "0" };
        var cell = XlsxWriter.Address(range.FirstColumn, range.FirstRow);
        string? hiddenCallerFormula = null;
        if (condition.First is ReferencedValidationOperand { Source: ReferencedValidationSource
            { HiddenCallerBand: { } hidden, ListRange: { } band } reference })
        {
            if (shownBands?.Contains(band) == true)
            {
                var oldCell = context.Cell;
                context.Cell = cell;
                try
                {
                    context.Unsupported("This hidden caller-relative list shares a source band with a displayed list. Lossy conversion retains the ordinary relative reference to preserve the displayed list's existing behavior after worksheet deletion.");
                }
                finally { context.Cell = oldCell; }
            }
            else { hiddenCallerFormula = definitions.CallerBandFormula(reference, hidden, band); }
        }
        // Calc can retain the original coordinate after resaving a cross-sheet copy.
        // Keep local time bounds and the blank check at the copied cell.
        var singleCell = range.FirstColumn == range.LastColumn && range.FirstRow == range.LastRow;
        var relativeDate1904 = singleCell && condition.First is ReferencedValidationOperand
            { Source: ReferencedValidationSource { RelativeDate: { } date } dateReference }
            ? definitions.CallerRelativeDateFormula(dateReference, date, sheet, range, blankBound) : null;
        if (singleCell && condition.WarnOnRelativeDate1904Fallback && relativeDate1904 is null)
        {
            var previous = context.Cell;
            context.Cell = cell;
            try
            {
                context.Unsupported("This explicitly qualified relative 1904 DATE bound can resolve to a different cell in a native spreadsheet editor. Lossy conversion retains the native rule.");
            }
            finally { context.Cell = previous; }
        }
        var callerRelativeTimeBound = condition is { Type: "time", First: { } lower }
            && (condition switch
            {
                { Second: null } => singleCell && IsRelativeCell(lower, false),
                // One grouped rule uses the same relative column offsets on each validated row.
                { Operator: "between" or "notBetween", Second: { } upperBound } =>
                    IsRelativeCell(lower, !singleCell) && (IsRelativeCell(upperBound, !singleCell)
                        || singleCell && FitsLiteral(upperBound, rule.AllowEmpty))
                    || singleCell && IsRelativeCell(upperBound, false) && FitsLiteral(lower, true),
                _ => false
            });
        var temporal = singleCell && automaticCalculation && condition is
            { First: LocalValidationOperand { TemporalOwner: { } owner } local, Second: null }
            && owner.Equals(sheet, StringComparison.OrdinalIgnoreCase)
            ? definitions.TemporalTrackerFormula(condition.Operator, local.Offset, sheet, blankBound) : null;
        var recipientTemporal = automaticCalculation
            ? definitions.RecipientTemporalOperand(condition, range, sheet, blankBound) : null;
        var fixedTimeInterval = automaticCalculation
            ? definitions.FixedTimeIntervalBounds(condition, range, sheet) : null;
        if (directTime is not null || fixedTimeInterval is not null || condition.UseForeignRecipientTime && recipientTemporal is not null)
        {
            var previous = context.Cell;
            context.Cell = cell;
            try
            {
                context.Unsupported(recipientTemporal is not null && range.FirstColumn != range.LastColumn
                    ? "Excel can reject logical FALSE or stored errors that Calc accepts in this TIME validation. Calc can make different decisions in the converted workbook immediately after a fixed foreign bound is deleted and before reopening."
                    : directTime is not null
                        ? condition.FixedTimeIntervalSpansWorksheets
                            ? "This Calc TIME validation keeps explicit fixed bounds on the authored worksheet and another sheet. Excel's validation decisions after copies or bound edits have not been qualified. Editors can disagree on stored errors."
                            : "This Calc TIME validation keeps both explicit fixed bounds on the authored worksheet. Excel's validation decisions after copies or bound edits have not been qualified. Editors can disagree on stored errors."
                        : "Excel and Calc can disagree on whether a stored error is allowed in a recipient cell of this TIME validation.");
            }
            finally { context.Cell = previous; }
        }
        var mixedAxisTime = singleCell && automaticCalculation ? definitions.MixedAxisTimeBounds(condition, range, sheet, blankBound) : null;
        if (mixedAxisTime is not null)
        {
            var previous = context.Cell;
            context.Cell = cell;
            try
            {
                context.Unsupported("This Calc mixed-axis TIME validation keeps its worksheet axis editable. Excel's validation decisions for blank and typed values after edits to the rule or its bounds have not been qualified.");
            }
            finally { context.Cell = previous; }
        }
        string? groupedTemporalWarning = null;
        if (blankAllowedDate is not null || condition.UseLaterRowDate1904 && recipientTemporal is not null)
        {
            var laterBound = condition.First as LocalValidationOperand ?? condition.Second as LocalValidationOperand;
            // Keep the established diagnostic for the original below-right profile.
            var logical = blankAllowedDate is not null || laterBound is { Offset: { Row: 1, Column: 2 } }
                ? "logical TRUE" : "logical values";
            groupedTemporalWarning = condition.Operator == "notBetween"
                ? $"Excel can reject stored errors that Calc accepts outside this DATE interval, and can accept {logical} that Calc rejects when the bounds include the first day of the 1904 date system."
                : $"Excel can reject {logical} and stored errors that Calc accepts in this DATE validation when the bounds include the first day of the 1904 date system.";
        }
        var groupedTemporal = blankAllowedDate ?? directTime ?? fixedTimeInterval ?? recipientTemporal?.SortedBounds ?? mixedAxisTime
            ?? (recipientTemporal is null && automaticCalculation && !sameSideDateConflict && condition.GroupedTemporalOrigin is not null
                ? definitions.GroupedTemporalBounds(condition, range, sheet, blankBound, out groupedTemporalWarning) : null);
        if (groupedTemporalWarning is not null)
        {
            var previous = context.Cell;
            context.Cell = cell;
            try { context.Unsupported(groupedTemporalWarning); }
            finally { context.Cell = previous; }
        }
        // Qualified bounds check the blank policy at the recipient.
        var callerTemporalBlankGuard = recipientTemporal is not null
            || automaticCalculation && condition.UseDefaultDateAbsolutePairBlankGuard
                && definitions.CanUseDefaultDateAbsolutePairBlankGuard
            || condition.UseCallerDate1904BlankGuard
                && (singleCell || condition.UseGroupedDate1904BlankGuard
                    || condition is { First: InlineValidationOperand, Second: null })
            || singleCell && relativeDate1904 is not null;
        var operandCaller = callerRelativeTimeBound ? null : cell;
        var destination = callerRelativeTimeBound || callerTemporalBlankGuard || temporal is not null || groupedTemporal is not null
            ? definitions.CurrentValidationCell : cell;
        if (fixedTimeInterval is not null || !singleCell && callerTemporalBlankGuard
            && (recipientTemporal is not null
                || condition is { First: ReferencedValidationOperand, Second: ReferencedValidationOperand }))
        {
            // Calc can rebase an adjacent validation's guard when saving an edited group.
            destination = definitions.GroupValidationCell;
        }
        var absoluteTemporalComparison = singleCell && condition is
        {
            Type: "date" or "time", Second: null,
            First: LocalValidationOperand { Offset: { FixedRow: true, FixedColumn: true } }
        };
        var allowNativeBlank = rule.AllowEmpty && (callerRelativeTimeBound || callerTemporalBlankGuard
            || absoluteTemporalComparison || temporal is not null || groupedTemporal is not null
            || binding.UsesTypedMembership || !explicitBlank && type != "custom");
        await writer.WriteStartElementAsync(prefix, "dataValidation", ns).ConfigureAwait(false);
        await Attribute("type", type).ConfigureAwait(false);
        if (typed) { await Attribute("operator", condition.Operator).ConfigureAwait(false); }
        if (type == "list") { await Attribute("showDropDown", rule.ShowList ? "0" : "1").ConfigureAwait(false); }
        await Attribute("allowBlank", allowNativeBlank ? "1" : "0").ConfigureAwait(false);
        await Attribute("showInputMessage", rule.Help?.Display == true ? "1" : "0").ConfigureAwait(false);
        await Attribute("showErrorMessage", rule.Error?.Display == true ? "1" : "0").ConfigureAwait(false);
        if (rule.Help is { } help)
        { await Attribute("promptTitle", help.Title).ConfigureAwait(false); await Attribute("prompt", help.Text).ConfigureAwait(false); }
        if (rule.Error is { } error)
        {
            await Attribute("errorStyle", error.Style).ConfigureAwait(false);
            await Attribute("errorTitle", error.Title).ConfigureAwait(false);
            await Attribute("error", error.Text).ConfigureAwait(false);
        }
        var address = cell;
        if (range.FirstColumn != range.LastColumn || range.FirstRow != range.LastRow)
        { address += ":" + XlsxWriter.Address(range.LastColumn, range.LastRow); }
        if (!extended) { await Attribute("sqref", address).ConfigureAwait(false); }
        var formula = extended ? binding.SourceFormula ?? ExtendedFormula(condition)
            : dateInterval ? definitions.DateIntervalFormula(condition, cell, sheet, range)
            : condition.First is { } first ? hiddenCallerFormula ?? relativeDate1904 ?? groupedTemporal?.Lower ?? temporal ?? binding.SourceFormula
                ?? RenderOperand(first)
            : blankOnly ? "NOT(ISBLANK(" + cell + "))" : null;
        if (formula is not null)
        {
            await writer.WriteStartElementAsync(prefix, "formula1", ns).ConfigureAwait(false);
            if (extended) { await writer.WriteStartElementAsync("xm", "f", Excel).ConfigureAwait(false); }
            // The bound guards preserve the blank response in Excel. The qualified
            // temporal rules also need the native flag for Calc to allow physical blanks.
            if (explicitBlank) { formula = "IF(ISBLANK(" + destination + ")," + blankBound + "," + formula + ")"; }
            await XlsxWriter.WriteTextAsync(writer, formula).ConfigureAwait(false);
            if (extended) { await writer.WriteEndElementAsync().ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (!dateInterval && condition.Second is { } second)
        {
            await writer.WriteStartElementAsync(null, "formula2", Main).ConfigureAwait(false);
            var upper = groupedTemporal?.Upper ?? RenderOperand(second);
            if (explicitBlank && rule.AllowEmpty) { upper = "IF(ISBLANK(" + destination + ")," + blankBound + "," + upper + ")"; }
            await XlsxWriter.WriteTextAsync(writer, upper).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (extended) { await writer.WriteElementStringAsync("xm", "sqref", Excel, address).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, XlsxWriter.EscapeName(value));

        string RenderOperand(ValidationOperand operand)
            => operand is LocalValidationOperand && recipientTemporal is { } tracked
                ? tracked.Relative : definitions.OperandFormula(operand, operandCaller, sheet, range);

        static bool IsRelativeCell(ValidationOperand operand, bool requireSameRow)
            => operand is LocalValidationOperand { Offset: { FixedRow: false, FixedColumn: false } offset }
                && (!requireSameRow || offset.Row == 0);

        bool FitsLiteral(ValidationOperand operand, bool guarded)
            => operand is InlineValidationOperand literal && (!guarded
                || literal.Value.Length + definitions.CurrentValidationCell.Length + blankBound.Length
                    + "IF(ISBLANK(),,)".Length <= 255);

        string ExtendedFormula(ValidationCondition condition)
        {
            var range = SpreadsheetValidations.ProjectedList(condition)?.RectangularList
                ?? throw new InvalidOperationException("An extended list has no rectangular source.");
            return definitions.ExtendedProjectionFormula(range);
        }
    }

    public void Dispose()
    {
        ReleasePrepared();
        reservation?.Dispose();
    }

    private void ReleasePrepared()
    {
        prepared = null;
        preparedReservation?.Dispose();
        preparedReservation = null;
    }
}
