using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetValidations
{
    private const string SpreadsheetXml = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const int LookupFieldCount = 8;
    private const int LookupRows = SheetGeometry.MaxRows;
    private static readonly string[] ExtendedFieldNames =
    [
        "_OdsOox.ProjectedFirstColumn", "_OdsOox.ProjectedLastColumn", "_OdsOox.ProjectedFirstRow",
        "_OdsOox.ProjectedLastRow", "_OdsOox.ProjectedHelperColumn", "_OdsOox.ProjectedHelperSheet",
        "_OdsOox.ProjectedSourceSheet", "_OdsOox.ProjectedOrdinal"
    ];
    private bool hasExtendedProjection;
    private int extendedLookupSheet;
    private int extendedLookupColumns;
    private int extendedLookupFirstColumn;
    private (int Sheet, int Column) projectionErrorCell;

    public string ExtendedProjectionFormula(ValidationListRange range)
    {
        var (left, right, width) = ListAxis.Columns(range).CallerFormula(CallerColumn);
        var (top, bottom, height) = ListAxis.Rows(range).CallerFormula(CallerRow);
        // Excel evaluates a direct OFFSET as a list reference even if the selected
        // projection contains blanks. Keep the lookup in the scalar arguments.
        var ordinal = $"_xlfn.MINIFS({Name(ProjectionLookupField.Ordinal)},{Name(ProjectionLookupField.SourceSheet)},_xlfn.SHEET(),"
            + $"{Name(ProjectionLookupField.FirstColumn)},{left},{Name(ProjectionLookupField.LastColumn)},{right},"
            + $"{Name(ProjectionLookupField.FirstRow)},\"<=\"&({top}),{Name(ProjectionLookupField.LastRow)},\">=\"&({bottom}))";
        var rows = Invariant(LookupRows);
        var row = $"MOD({ordinal},{rows})+1";
        var column = $"INT({ordinal}/{rows})+1";
        var helper = At(ProjectionLookupField.HelperSheet);
        var anchor = formulas.UsesR1C1StringReferences ? $"INDIRECT(ADDRESS(1,1,1,0,{helper}),0)" : $"INDIRECT(ADDRESS(1,1,1,TRUE(),{helper}))";
        var down = $"IF({ordinal}>0,({top}-{At(ProjectionLookupField.FirstRow)})*{width},0)";
        var across = $"{At(ProjectionLookupField.HelperColumn)}-1";
        var length = $"IF({ordinal}>0,{height}*{width},1)";
        return $"OFFSET({anchor},{down},{across},{length},1)";

        string At(ProjectionLookupField field) => $"INDEX({Name(field)},{row},{column})";
        static string Name(ProjectionLookupField field) => ExtendedFieldNames[(int)field];
    }

    private void PlanExtendedProjectionLookup(SheetNames workbook, ref int candidate)
    {
        if (!hasExtendedProjection) { return; }
        extendedLookupSheet = workbook.AddAuxiliary(SourceSheetPrefix, ref candidate);
        extendedLookupColumns = projectionBands.Count / LookupRows + 1;
        // A workbook with only invalid bindings still needs a physical error
        // cell. Leave column B free for generated sheet indices in that case.
        extendedLookupFirstColumn = projectionErrorCell.Sheet == 0 ? 3 : 1;
        if (projectionErrorCell.Sheet == 0)
        { projectionErrorCell = (extendedLookupSheet, extendedLookupFirstColumn + LookupFieldCount); }
        Retain(16L * projectionBands.Count);
        foreach (var (source, columns) in projectionColumns)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var first = projectionLookupBands.Count;
            foreach (var bands in columns.Values)
            {
                foreach (var band in bands)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    projectionLookupBands.Add(projectionBands[band.Index]);
                }
            }
            if (extendedLookupColumns == 1)
            {
                Retain(128 + source.Length);
                projectionLookupSources.Add(source, projectionLookupBands.Count - first == 1
                    ? new(0, 0, 0, projectionLookupBands[first])
                    : new(extendedLookupSheet, first + 2, projectionLookupBands.Count + 1, null));
            }
        }
        sourceSheets.Add(new(extendedLookupSheet, 0, projectionLookupBands.Count - 1, ValidationSourceKind.ExtendedProjectionLookup));
    }

    private IEnumerable<DefinedFormula> ExtendedProjectionLookupNames(SheetNames workbook)
    {
        if (!hasExtendedProjection) { yield break; }
        var sheet = OpenFormula.QuoteSheet(workbook.Names[extendedLookupSheet - 1]);
        var lastRow = Invariant((int)Math.Min(LookupRows, projectionBands.Count + 1L));
        for (var field = ProjectionLookupField.FirstColumn; field <= ProjectionLookupField.Ordinal; field++)
        {
            var first = ExtendedLookupColumn(field, 0);
            var last = ExtendedLookupColumn(field, extendedLookupColumns - 1);
            yield return new(ExtendedFieldNames[(int)field], null, $"{sheet}!${first}$1:${last}${lastRow}");
        }
    }

    private async Task<int> WriteExtendedProjectionLookupAsync(XmlWriter writer, ValidationSourceSheet source, GeneratedSheetIndices? indices)
    {
        var count = (long)source.LastList - source.FirstList + 1;
        var lastRow = (int)Math.Min(LookupRows, count + 1);
        for (var row = 1; row <= lastRow; row++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var rowText = Invariant(row);
            await writer.WriteStartElementAsync(null, "row", SpreadsheetXml).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, rowText).ConfigureAwait(false);
            if (indices is not null) { await indices.WriteCellAsync(writer, row).ConfigureAwait(false); }
            for (var field = ProjectionLookupField.FirstColumn; field <= ProjectionLookupField.Ordinal; field++)
            {
                for (var page = 0; page < extendedLookupColumns; page++)
                {
                    var ordinal = (long)page * LookupRows + row - 1;
                    // A missing cell in a lookup range lets Excel bypass membership checks.
                    // Pad with the sentinel's values. Sheet number zero never matches a caller.
                    var band = ordinal == 0 || ordinal > count ? null : projectionLookupBands[source.FirstList + (int)ordinal - 1];
                    await WriteProjectionLookupCellAsync(writer, ExtendedLookupColumn(field, page) + rowText, field, band,
                        band is null ? 0 : (int)ordinal).ConfigureAwait(false);
                }
            }
            if (row == 1 && source.Index == projectionErrorCell.Sheet)
            { await WriteProjectionErrorCellAsync(writer, XlsxWriter.ColumnName(projectionErrorCell.Column) + "1").ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        return lastRow;
    }

    private string ExtendedLookupColumn(ProjectionLookupField field, int page)
        => XlsxWriter.ColumnName(extendedLookupFirstColumn + (int)field * extendedLookupColumns + page);

    private async Task WriteProjectionLookupCellAsync(XmlWriter writer, string address, ProjectionLookupField field, ProjectionBand? band, int ordinal)
    {
        await writer.WriteStartElementAsync(null, "c", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
        if (field == ProjectionLookupField.HelperSheet)
        {
            await writer.WriteAttributeStringAsync(null, "t", null, "inlineStr").ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "is", SpreadsheetXml).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "t", SpreadsheetXml).ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, workbook.Names[(band?.Sheet ?? projectionErrorCell.Sheet) - 1]).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        else if (field == ProjectionLookupField.SourceSheet && band is not null)
        {
            await writer.WriteElementStringAsync(null, "f", SpreadsheetXml, $"_xlfn.SHEET({OpenFormula.QuoteSheet(band.Source)}!$A$1)").ConfigureAwait(false);
        }
        else
        {
            var number = field switch
            {
                ProjectionLookupField.FirstColumn => band?.Columns.First ?? 0,
                ProjectionLookupField.LastColumn => band?.Columns.Last ?? 0,
                ProjectionLookupField.FirstRow => band?.Rows.First ?? 0,
                ProjectionLookupField.LastRow => band?.Rows.Last ?? 0,
                ProjectionLookupField.HelperColumn => band?.Column ?? projectionErrorCell.Column,
                ProjectionLookupField.SourceSheet => 0,
                ProjectionLookupField.Ordinal => ordinal,
                _ => throw new InvalidOperationException("An unknown projection field was selected.")
            };
            await writer.WriteElementStringAsync(null, "v", SpreadsheetXml, Invariant(number)).ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static Task WriteProjectionErrorCellAsync(XmlWriter writer, string address)
        => WriteProjectionValueCellAsync(writer, address, "#N/A", "e");

    private static async Task WriteProjectionValueCellAsync(XmlWriter writer, string address, string value, string? type)
    {
        await writer.WriteStartElementAsync(null, "c", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
        if (type is not null) { await writer.WriteAttributeStringAsync(null, "t", null, type).ConfigureAwait(false); }
        await writer.WriteElementStringAsync(null, "v", SpreadsheetXml, value).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private enum ProjectionLookupField { FirstColumn, LastColumn, FirstRow, LastRow, HelperColumn, HelperSheet, SourceSheet, Ordinal }
}
