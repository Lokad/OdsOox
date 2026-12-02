using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetValidations
{
    internal const string TemporalSheetPrefix = "_OdsOoxTemporal";
    private readonly record struct TemporalTracker(int Sheet, bool FixedRow, int Axis);
    private Dictionary<TemporalTracker, int>? temporalTrackers;
    private List<TemporalTracker>? temporalRows;
    private string? temporalSheet;

    private static bool IsTemporalTracker(string operation, OpenFormula.LocalValidationOffset offset)
        => operation == "lessThan" && offset is { FixedRow: true, Row: > 0, FixedColumn: false, Column: 0 }
            || operation == "greaterThanOrEqual" && offset is { FixedRow: false, Row: 0, FixedColumn: true, Column: > 0 };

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
        var axis = "INDIRECT(\"" + helper + "!$A$" + row.ToString(CultureInfo.InvariantCulture) + "\")";
        var bound = offset.FixedRow
            ? "INDEX($A$1:$XFD$1048576," + axis + ",COLUMN())"
            : "INDEX($A$1:$XFD$1048576,ROW()," + axis + ")";
        // Excel compares text differently and rejects native #N/A bounds. The
        // text case uses the caller itself, including finite negative numbers.
        // Numeric zero preserves Calc's sign boundary for the #N/A case.
        var formula = offset.FixedRow ? $"IF(ISTEXT({bound}),{CurrentValidationCell},{bound})" : $"IF(ISNA({bound}),0,{bound})";
        if (formula.Length + CurrentValidationCell.Length + blankBound.Length + "IF(ISBLANK(),,)".Length > 255) { return null; }
        if (!known)
        {
            Retain(64);
            (temporalTrackers ??= []).Add(tracker, row);
            (temporalRows ??= []).Add(tracker);
        }
        return formula;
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
        if (temporalRows is not { Count: > 0 } rows || temporalSheet is not { } name) { return; }
        // A reference discovered during emission must never bind to our helper.
        if (workbook.HasReference(name))
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.InvalidSheetName,
                "A temporal validation helper would capture an authored worksheet reference.");
        }
        sourceSheets.Add(new(workbook.Add(name), 0, rows.Count - 1, ValidationSourceKind.TemporalTrackers));
    }

    private async Task<int> WriteTemporalTrackersAsync(XmlWriter writer, GeneratedSheetIndices? indices)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = temporalRows ?? throw new InvalidOperationException("The temporal validation sheet has no trackers.");
        for (var i = 0; i < rows.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var tracker = rows[i];
            var sheet = OpenFormula.QuoteSheet(workbook.Names[tracker.Sheet]);
            var anchor = tracker.FixedRow ? "$A$" + tracker.Axis.ToString(CultureInfo.InvariantCulture)
                : "$" + XlsxWriter.ColumnName(tracker.Axis) + "$1";
            var function = tracker.FixedRow ? "ROW" : "COLUMN";
            var row = (i + 1).ToString(CultureInfo.InvariantCulture);
            await writer.WriteStartElementAsync(null, "row", main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, row).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "c", main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, "A" + row).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "f", main).ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, $"{function}({sheet}!{anchor})").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteElementStringAsync(null, "v", main, tracker.Axis.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            if (indices is not null) { await indices.WriteCellAsync(writer, i + 1).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        return rows.Count;
    }
}
