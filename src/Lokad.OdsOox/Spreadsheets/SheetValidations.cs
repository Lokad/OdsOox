using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct ValidationRange(int FirstColumn, int LastColumn, int FirstRow, int LastRow, ValidationRule Rule);

internal sealed class SheetValidations(SpreadsheetValidations definitions, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private readonly List<ValidationRange> ranges = [];
    private readonly Dictionary<(int First, int Last, ValidationRule Rule), int> lastRanges = [];
    private IMemoryReservation? reservation;
    private bool hasProjectedLists;

    public void Add(string? name, int column, int columns, int row, int rows)
    {
        if (name is null) { return; }
        var rule = definitions.Resolve(name);
        if (rule.Condition is not { } condition || !definitions.TryUseNativeValues(condition))
        { context.Unsupported("The cell's content-validation rule is outside the supported validation profile and its binding is omitted."); return; }
        var key = (column, column + columns - 1, rule);
        var range = new ValidationRange(column, key.Item2, row, row + rows - 1, rule);
        if (!definitions.CanBind(condition, range)) { return; }
        hasProjectedLists |= SpreadsheetValidations.ProjectedList(condition) is not null;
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
        if (hasProjectedLists)
        {
            using var scratch = context.Reserve(budget, checked(65536 + 128L * ranges.Count));
            var prepared = new List<BoundValidation>(ranges.Count);
            var caller = context.Cell;
            try
            {
                foreach (var range in ranges)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var source = range.Rule.Condition is { } condition ? SpreadsheetValidations.ProjectedList(condition) : null;
                    if (source?.RectangularList is { } rectangle)
                    {
                        foreach (var binding in definitions.BindRectangularList(range, rectangle, sheet, automaticCalculation)) { AddPrepared(binding); }
                    }
                    else if (source is { HasRelativeProjection: true, ProjectedListRanges: { } relative })
                    {
                        foreach (var binding in definitions.BindRelativeSelector(source, relative, range, sheet, automaticCalculation)) { AddPrepared(binding); }
                    }
                    else if (source?.ProjectedListRanges is not { } branches
                        || definitions.PrepareProjectedSelector(source, branches, range, sheet, automaticCalculation))
                    { AddPrepared(new(range, null)); }
                }
            }
            finally { context.Cell = caller; }
            if (prepared.Count == 0) { return; }
            await StartAsync(prepared.Count).ConfigureAwait(false);
            foreach (var binding in prepared) { await WriteRuleAsync(binding.Range, binding.SourceFormula).ConfigureAwait(false); }

            void AddPrepared(BoundValidation binding)
            {
                // Excel caps the children of dataValidations even though the schema does not.
                if (prepared.Count >= 65_534)
                {
                    context.Cell = XlsxWriter.Address(binding.Range.FirstColumn, binding.Range.FirstRow);
                    context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                        "Rectangular list bindings exceed the XLSX worksheet validation count.");
                }
                if (prepared.Count == prepared.Capacity)
                {
                    var capacity = Math.Min(65_534, checked(prepared.Capacity * 2));
                    context.Grow(scratch, checked(65536 + 128L * capacity));
                    prepared.Capacity = capacity;
                }
                prepared.Add(binding);
            }
        }
        else
        {
            await StartAsync(ranges.Count).ConfigureAwait(false);
            foreach (var range in ranges) { await WriteRuleAsync(range, null).ConfigureAwait(false); }
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        async Task StartAsync(int count)
        {
            await writer.WriteStartElementAsync(null, "dataValidations", Main).ConfigureAwait(false);
            await Attribute("count", count.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        }

        async Task WriteRuleAsync(ValidationRange range, string? sourceFormula)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var rule = range.Rule;
            if (rule.Condition is not { } condition) { return; }
            var blankOnly = condition.Type == "none" && !rule.AllowEmpty;
            var dateInterval = SpreadsheetValidations.IsComputedDateInterval(condition);
            var type = blankOnly || dateInterval ? "custom" : condition.Type;
            var typed = type is not ("none" or "list" or "custom");
            var referencedBound = condition.First is ReferencedValidationOperand or LocalValidationOperand
                || condition.Second is ReferencedValidationOperand or LocalValidationOperand;
            var explicitBlank = typed && (!rule.AllowEmpty || referencedBound);
            var blankBound = !rule.AllowEmpty ? "NA()" : condition.Operator switch
            { "notEqual" or "lessThan" or "notBetween" => "1", "greaterThan" => "-1", _ => "0" };
            var cell = XlsxWriter.Address(range.FirstColumn, range.FirstRow);
            await writer.WriteStartElementAsync(null, "dataValidation", Main).ConfigureAwait(false);
            await Attribute("type", type).ConfigureAwait(false);
            if (typed) { await Attribute("operator", condition.Operator).ConfigureAwait(false); }
            if (condition.Type == "list") { await Attribute("showDropDown", rule.ShowList ? "0" : "1").ConfigureAwait(false); }
            await Attribute("allowBlank", rule.AllowEmpty && !explicitBlank && type != "custom" ? "1" : "0").ConfigureAwait(false);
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
            await Attribute("sqref", address).ConfigureAwait(false);
            var formula = dateInterval ? definitions.DateIntervalFormula(condition, cell, sheet, range)
                : condition.First is { } first ? sourceFormula ?? definitions.OperandFormula(first, cell, sheet, range)
                : blankOnly ? "NOT(ISBLANK(" + cell + "))" : null;
            if (formula is not null)
            {
                await writer.WriteStartElementAsync(null, "formula1", Main).ConfigureAwait(false);
                // Disable native blank bypass; encode acceptance through bounds that
                // accept the blank's numeric/length zero, or reject it with an error.
                if (explicitBlank) { formula = "IF(ISBLANK(" + cell + ")," + blankBound + "," + formula + ")"; }
                await XlsxWriter.WriteTextAsync(writer, formula).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (!dateInterval && condition.Second is { } second)
            {
                await writer.WriteStartElementAsync(null, "formula2", Main).ConfigureAwait(false);
                var upper = definitions.OperandFormula(second, cell, sheet, range);
                if (explicitBlank && rule.AllowEmpty) { upper = "IF(ISBLANK(" + cell + ")," + blankBound + "," + upper + ")"; }
                await XlsxWriter.WriteTextAsync(writer, upper).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, XlsxWriter.EscapeName(value));
    }

    public void Dispose() => reservation?.Dispose();
}
