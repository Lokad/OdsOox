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

    public void Add(string? name, int column, int columns, int row, int rows)
    {
        if (name is null) { return; }
        var rule = definitions.Resolve(name);
        if (rule.Condition is null || rule.Condition.List is ReferencedValidationList { Expression: null })
        { context.Unsupported("The cell's content-validation rule is outside the supported validation profile and its binding is omitted."); return; }
        definitions.UseNativeValues(rule.Condition);
        if (rule.Condition.List is { } list) { list.Used = true; }
        var key = (column, column + columns - 1, rule);
        if (lastRanges.TryGetValue(key, out var previous) && ranges[previous].LastRow + 1 == row)
        {
            ranges[previous] = ranges[previous] with { LastRow = row + rows - 1 };
            return;
        }
        var bytes = checked((65536 + (ranges.Count + 1L) * 1024 + 65535) / 65536 * 65536);
        if (reservation is null) { reservation = context.Reserve(budget, bytes); }
        else { context.Grow(reservation, bytes); }
        lastRanges[key] = ranges.Count;
        ranges.Add(new(column, key.Item2, row, row + rows - 1, rule));
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        if (ranges.Count == 0) { return; }
        await writer.WriteStartElementAsync(null, "dataValidations", Main).ConfigureAwait(false);
        await Attribute("count", ranges.Count.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        foreach (var range in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var rule = range.Rule;
            if (rule.Condition is not { } condition) { continue; }
            await writer.WriteStartElementAsync(null, "dataValidation", Main).ConfigureAwait(false);
            await Attribute("type", condition.Type).ConfigureAwait(false);
            if (condition.Type is not ("none" or "list")) { await Attribute("operator", condition.Operator).ConfigureAwait(false); }
            if (condition.List is not null) { await Attribute("showDropDown", rule.ShowList ? "0" : "1").ConfigureAwait(false); }
            await Attribute("allowBlank", rule.AllowEmpty ? "1" : "0").ConfigureAwait(false);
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
            var address = XlsxWriter.Address(range.FirstColumn, range.FirstRow);
            if (range.FirstColumn != range.LastColumn || range.FirstRow != range.LastRow)
            { address += ":" + XlsxWriter.Address(range.LastColumn, range.LastRow); }
            await Attribute("sqref", address).ConfigureAwait(false);
            if (condition.List is { } source)
            {
                await writer.WriteStartElementAsync(null, "formula1", Main).ConfigureAwait(false);
                await XlsxWriter.WriteTextAsync(writer, definitions.ListFormula(source)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            else if (condition.First is { } first)
            { await writer.WriteElementStringAsync(null, "formula1", Main, first).ConfigureAwait(false); }
            if (condition.Second is { } second)
            { await writer.WriteElementStringAsync(null, "formula2", Main, second).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, XlsxWriter.EscapeName(value));
    }

    public void Dispose() => reservation?.Dispose();
}
