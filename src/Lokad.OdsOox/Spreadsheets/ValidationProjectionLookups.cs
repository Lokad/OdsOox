using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetValidations
{
    private const string CallerRow = "ROW(INDIRECT(\"RC\",FALSE()))";
    private const string CallerColumn = "COLUMN(INDIRECT(\"RC\",FALSE()))";
    private readonly List<ProjectionBand> projectionLookupBands = [];
    private readonly Dictionary<string, ProjectionLookupSource> projectionLookupSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ProjectionLookupKey, string> projectionLookupNames = [];

    private void PlanProjectionLookups(SheetNames workbook, ref int candidate)
    {
        var sheet = 0;
        var nextRow = 1;
        foreach (var key in LookupKeys())
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!projectionLookupSources.TryGetValue(key.Source, out var source))
            {
                source = default;
                if (projectionColumns.TryGetValue(key.Source, out var columns))
                {
                    var count = columns.Values.Sum(bands => bands.Count);
                    if (count == 1)
                    { source = new(0, 0, 0, projectionBands[columns.Values.First().Min.Index]); }
                    else if (count <= SheetGeometry.MaxRows)
                    {
                        // Keep each source's lookup contiguous and reuse the projected values.
                        if (sheet == 0 || count > SheetGeometry.MaxRows - nextRow + 1)
                        {
                            sheet = workbook.AddAuxiliary(SourceSheetPrefix, ref candidate);
                            nextRow = 1;
                            sourceSheets.Add(new(sheet, projectionLookupBands.Count, -1, ValidationSourceKind.ProjectionLookup));
                        }
                        Retain(16L * count);
                        foreach (var bands in columns.Values)
                        {
                            foreach (var band in bands)
                            {
                                context.CancellationToken.ThrowIfCancellationRequested();
                                projectionLookupBands.Add(projectionBands[band.Index]);
                            }
                        }
                        source = new(sheet, nextRow, nextRow + count - 1, null);
                        nextRow += count;
                        sourceSheets[^1] = sourceSheets[^1] with { LastList = projectionLookupBands.Count - 1 };
                    }
                }
                Retain(128 + key.Source.Length);
                projectionLookupSources.Add(key.Source, source);
            }
            if (source.Sheet == 0 || projectionLookupNames.ContainsKey(key)) { continue; }
            Retain(192 + key.Source.Length);
            projectionLookupNames.Add(key, "_OdsOox.ValidationCopy" + Invariant(projectionLookupNames.Count + 1));
        }

        IEnumerable<ProjectionLookupKey> LookupKeys()
        {
            foreach (var definition in projectedNames.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (definition.Range.HasRelativeAxes) { yield return Key(definition.Range, definition.Scope, workbook); }
            }
            foreach (var definition in relativeProjectionNames.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (definition.Source.ProjectedListRanges is not { } ranges) { continue; }
                foreach (var range in ranges)
                {
                    if (range.HasRelativeAxes) { yield return Key(range, definition.Scope, workbook); }
                }
            }
        }
    }

    private string ProjectionReferenceForCopy(ProjectionBand? band, ValidationListRange range, int scope, SheetNames workbook)
    {
        if (!range.HasRelativeAxes) { return ProjectionReference(band, ListAxis.Rows(range), workbook); }
        var key = Key(range, scope, workbook);
        if (projectionLookupNames.TryGetValue(key, out var lookup))
        { return OpenFormula.QuoteSheet(workbook.Names[scope]) + "!" + lookup; }
        if (band is null && projectionLookupSources.TryGetValue(key.Source, out var source)) { band = source.SingleBand; }
        if (band is null) { return "#REF!"; }
        if (!key.Rows.Relative && (key.Rows.First < band.Rows.First || key.Rows.Last > band.Rows.Last)) { return "#REF!"; }
        if (!key.Columns.Relative && key.Columns.At(1) != band.Columns) { return "#REF!"; }
        var value = ProjectionReference(band, key.Rows, workbook);
        if (!key.Columns.Relative) { return value; }
        var (left, right, _) = key.Columns.CallerFormula(CallerColumn);
        return $"IF(OR({left}<>{Invariant(band.Columns.First)},{right}<>{Invariant(band.Columns.Last)}),#REF!,{value})";
    }

    private IEnumerable<DefinedFormula> ProjectionLookupNames(SheetNames workbook)
    {
        foreach (var (key, name) in projectionLookupNames)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var lookup = projectionLookupSources[key.Source];
            var (left, right, width) = key.Columns.CallerFormula(CallerColumn);
            var (top, bottom, height) = key.Rows.CallerFormula(CallerRow);
            var sheet = OpenFormula.QuoteSheet(workbook.Names[lookup.Sheet - 1]);
            var first = Invariant(lookup.First);
            var last = Invariant(lookup.Last);
            // A copied rule may need a band on a different helper sheet. The
            // matching band has the exact column span and contains both row endpoints.
            var choices = $"MATCH(1,({Column("A")}={left})*({Column("B")}={right})*({Column("C")}<={top})*({Column("D")}>={bottom}),0)";
            var row = $"(({top}-INDEX({Column("C")},{choices}))*{width}+1)";
            var col = $"INDEX({Column("E")},{choices})";
            var helper = $"INDEX({Column("F")},{choices})";
            var address = $"ADDRESS({row},{col},1,TRUE(),{helper})&\":\"&ADDRESS({row}+{height}*{width}-1,{col},1)";
            yield return new(name, key.Scope, $"INDIRECT(IFERROR({address},\"\"))");

            string Column(string letter) => $"{sheet}!${letter}${first}:${letter}${last}";
        }
    }

    private async Task<int> WriteProjectionLookupAsync(XmlWriter writer, ValidationSourceSheet source)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        for (var index = source.FirstList; index <= source.LastList; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var band = projectionLookupBands[index];
            var row = Invariant(index - source.FirstList + 1);
            await writer.WriteStartElementAsync(null, "row", main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, row).ConfigureAwait(false);
            await Number("A", band.Columns.First).ConfigureAwait(false);
            await Number("B", band.Columns.Last).ConfigureAwait(false);
            await Number("C", band.Rows.First).ConfigureAwait(false);
            await Number("D", band.Rows.Last).ConfigureAwait(false);
            await Number("E", band.Column).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "c", main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, "F" + row).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "t", null, "inlineStr").ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "is", main).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "t", main).ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, workbook.Names[band.Sheet - 1]).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);

            async Task Number(string col, int value)
            {
                await writer.WriteStartElementAsync(null, "c", main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "r", null, col + row).ConfigureAwait(false);
                await writer.WriteElementStringAsync(null, "v", main, Invariant(value)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        return source.LastList - source.FirstList + 1;
    }

    private static ProjectionLookupKey Key(ValidationListRange range, int scope, SheetNames workbook)
        => new(scope, range.Sheet ?? workbook.Names[scope], ListAxis.Columns(range), ListAxis.Rows(range));

    private readonly record struct ProjectionLookupKey(int Scope, string Source, ListAxis Columns, ListAxis Rows);
    private readonly record struct ProjectionLookupSource(int Sheet, int First, int Last, ProjectionBand? SingleBand);
}
