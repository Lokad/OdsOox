using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal class ValidationSource(string name)
{
    public string Name { get; } = name;
    public bool Used { get; set; }
}

internal sealed class LiteralValidationList(string name, string[] entries) : ValidationSource(name)
{
    public IReadOnlyList<string> Entries { get; } = entries;
    public int Sheet { get; set; }
    public int FirstRow { get; set; }
}

internal enum ValidationSourceKind { Literal, Projected, ProjectionLookup, ExtendedProjectionLookup, FixedProjection, TemporalTrackers }
internal readonly record struct ValidationSourceSheet(int Index, int FirstList, int LastList, ValidationSourceKind Kind);

internal sealed partial class SpreadsheetValidations
{
    private const int SourceRows = 1_048_576;
    public const string SourceSheetPrefix = "_OdsOoxValidation";
    private readonly List<LiteralValidationList> lists = [];
    private readonly List<ValidationSourceSheet> sourceSheets = [];
    private long retainedListEntries;

    private ValidationCondition? CompileList(ReadOnlySpan<char> source, string? basis, bool allowEmpty,
        bool calcHidden, bool standardHiddenChain)
    {
        if (source.Length != 0 && source[0] != '"')
        { return CompileSourceList(source, basis, allowEmpty, calcHidden, standardHiddenChain); }
        var remaining = source; var count = 0; long characters = 0;
        while (true)
        {
            if (!ReadEntry(ref remaining, out _, out var length)) { return Unsupported(); }
            count++; characters = checked(characters + length);
            Bound(length, 32_767, "A validation-list entry exceeds the native cell-text bound.");
            Bound(count, SourceRows, "One validation list exceeds a native worksheet column.");
            if (remaining.SequenceEqual(")")) { break; }
            if (!SpreadsheetConditionSyntax.Take(ref remaining, ";")) { return Unsupported(); }
        }
        // All entries stay live as source definitions until final helper-part/name writing.
        // Admit the exact array, strings and copy overlap before decoding any entry.
        retainedListEntries = checked(retainedListEntries + count); Retain(characters);
        var entries = new string[count]; remaining = source;
        for (var i = 0; i < count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            _ = ReadEntry(ref remaining, out var raw, out _);
            entries[i] = raw.ToString().Replace("\"\"", "\"", StringComparison.Ordinal);
            if (i + 1 < count) { _ = SpreadsheetConditionSyntax.Take(ref remaining, ";"); }
        }
        // Dotted native names are outside OpenFormula.IsName's accepted source profile.
        // Neither declared nor previously undefined supported source names can be captured.
        var name = "_OdsOox.Validation" + (lists.Count + 1).ToString(CultureInfo.InvariantCulture);
        var list = new LiteralValidationList(name, entries); lists.Add(list);
        return new("list", "between", new ReferencedValidationOperand(list), null);

        ValidationCondition? Unsupported()
        {
            context.Unsupported("Only semicolon-separated quoted literal validation-list entries are mapped; this rule is omitted."); return null;
        }
    }

    private bool ReadEntry(ref ReadOnlySpan<char> source, out ReadOnlySpan<char> raw, out int length)
    {
        raw = []; length = 0;
        if (source.Length == 0 || source[0] != '"') { return false; }
        var i = 1;
        while (i < source.Length)
        {
            if ((i & 4095) <= 1) { context.CancellationToken.ThrowIfCancellationRequested(); }
            if (source[i] != '"') { length++; i++; continue; }
            if (i + 1 < source.Length && source[i + 1] == '"') { length++; i += 2; continue; }
            raw = source[1..i]; source = source[(i + 1)..].TrimStart(); return true;
        }
        return false;
    }

    public IReadOnlyList<ValidationSourceSheet> PrepareSources(SheetNames workbook)
    {
        var sheet = 0; var nextRow = 1; var candidate = 1;
        for (var i = 0; i < lists.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); var list = lists[i];
            if (!list.Used) { continue; }
            if (sheet == 0 || list.Entries.Count > SourceRows - nextRow + 1)
            {
                if (sourceSheets.Count != 0) { sourceSheets[^1] = sourceSheets[^1] with { LastList = i - 1 }; }
                sheet = workbook.AddAuxiliary(SourceSheetPrefix, ref candidate); nextRow = 1;
                // Source plans/list growth overlap are covered by the definition's per-list charge.
                sourceSheets.Add(new(sheet, i, lists.Count - 1, ValidationSourceKind.Literal));
            }
            list.Sheet = sheet; list.FirstRow = nextRow; nextRow += list.Entries.Count;
        }
        PlanProjectionSheets(workbook, ref candidate);
        PlanExtendedProjectionLookup(workbook, ref candidate);
        PlanProjectionLookups(workbook, ref candidate);
        PlanFixedProjectionSheets(workbook, ref candidate);
        PlanTemporalTrackerSheet();
        context.Sheet = null; return sourceSheets;
    }

    public async Task WriteSourceAsync(XmlWriter writer, ValidationSourceSheet source, GeneratedSheetIndices? indices)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        await writer.WriteStartElementAsync(null, "worksheet", main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "sheetData", main).ConfigureAwait(false);
        int lastRow;
        if (source.Kind == ValidationSourceKind.Projected)
        {
            await WriteProjectionRowAsync(writer, source, indices).ConfigureAwait(false);
            lastRow = 1;
        }
        else if (source.Kind == ValidationSourceKind.ProjectionLookup)
        { lastRow = await WriteProjectionLookupAsync(writer, source).ConfigureAwait(false); }
        else if (source.Kind == ValidationSourceKind.ExtendedProjectionLookup)
        { lastRow = await WriteExtendedProjectionLookupAsync(writer, source, indices).ConfigureAwait(false); }
        else if (source.Kind == ValidationSourceKind.FixedProjection)
        { lastRow = await WriteFixedProjectionAsync(writer, source, indices).ConfigureAwait(false); }
        else if (source.Kind == ValidationSourceKind.TemporalTrackers)
        { lastRow = await WriteTemporalTrackersAsync(writer, indices).ConfigureAwait(false); }
        else { lastRow = await WriteLiteralRowsAsync(writer, source, indices).ConfigureAwait(false); }
        if (indices is not null) { await indices.WriteRemainingRowsAsync(writer, lastRow).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private async Task<int> WriteLiteralRowsAsync(XmlWriter writer, ValidationSourceSheet source, GeneratedSheetIndices? indices)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var lastRow = 0;
        for (var i = source.FirstList; i <= source.LastList; i++)
        {
            var list = lists[i]; if (!list.Used) { continue; }
            for (var j = 0; j < list.Entries.Count; j++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                lastRow = list.FirstRow + j;
                var row = lastRow.ToString(CultureInfo.InvariantCulture);
                await writer.WriteStartElementAsync(null, "row", main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "r", null, row).ConfigureAwait(false);
                await WriteValidationListTextAsync(writer, "A" + row, list.Entries[j]).ConfigureAwait(false);
                if (indices is not null) { await indices.WriteCellAsync(writer, lastRow).ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        return lastRow;
    }

    private static async Task WriteValidationListTextAsync(XmlWriter writer, string address, string text)
    {
        await writer.WriteStartElementAsync(null, "c", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "t", null, "inlineStr").ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "is", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "t", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("xml", "space", null, "preserve").ConfigureAwait(false);
        await XlsxWriter.WriteTextAsync(writer, text).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
