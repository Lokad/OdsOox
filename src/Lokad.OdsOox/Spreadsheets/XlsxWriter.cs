using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class XlsxWriter(StreamingZipWriter archive, SheetNames workbook, SpreadsheetStyles styles, SpreadsheetFormulas formulas, SpreadsheetSettings settings, PackageImages images, DocumentProperties properties, PackageRdf rdf, IMemoryBudget budget, ConversionContext context)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    // Automatic slice fills need a palette in consumers that do not supply a default theme.
    private static readonly DocumentTheme CircularChartTheme = new("Chart colors", "Chart colors",
        ["000000", "FFFFFF", "000000", "FFFFFF", "18A303", "0369A3", "A33E03", "8E03A3", "C99C00", "C9211E", "0000EE", "551A8B"]);
    private readonly List<int> drawings = [];
    private int chartCount;
    private bool hasCircularChart;
    private readonly List<int> commentSheets = [];

    public async Task WriteWorksheetAsync(int index, string name, SheetPrintLayout? print, SheetValidations validations, SheetFilter? filter,
        SheetGeometry geometry, bool? rightToLeft, string? tabColor, Func<XmlWriter, SheetHyperlinks, SheetDrawings, SheetComments, Task> writeSheet)
    {
        var visible = !workbook.IsHidden(index);
        if (rightToLeft is not null || index == 1 && !visible) { settings.RequireView(); }
        settings.Match(name, index, visible);
        settings.ValidateZeros(print?.Layout.Zeros ?? true);
        using var hyperlinks = new SheetHyperlinks(workbook, budget, context);
        using var pictures = new SheetDrawings(images, budget, context);
        using var comments = new SheetComments(budget, context);
        await WritePartAsync("xl/worksheets/sheet" + Invariant(index) + ".xml", async writer =>
        {
            await writer.WriteStartElementAsync(null, "worksheet", Main).ConfigureAwait(false);
            var codeName = settings.CodeName(name);
            var hasPageSetupProperties = print is not null || settings.PageBreakGuides is not null;
            if (hasPageSetupProperties || filter?.Active == true || codeName is not null || tabColor is not null)
            {
                await writer.WriteStartElementAsync(null, "sheetPr", Main).ConfigureAwait(false);
                if (codeName is not null) { await writer.WriteAttributeStringAsync(null, "codeName", null, codeName).ConfigureAwait(false); }
                if (filter?.Active == true) { await writer.WriteAttributeStringAsync(null, "filterMode", null, "1").ConfigureAwait(false); }
                if (tabColor is not null)
                {
                    await writer.WriteStartElementAsync(null, "tabColor", Main).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "rgb", null, tabColor).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                if (hasPageSetupProperties)
                {
                    await writer.WriteStartElementAsync(null, "pageSetUpPr", Main).ConfigureAwait(false);
                    if (print is not null)
                    { await writer.WriteAttributeStringAsync(null, "fitToPage", null, print.Layout.FitWidth is not null || print.Layout.FitHeight is not null ? "1" : "0").ConfigureAwait(false); }
                    if (settings.PageBreakGuides is { } guides)
                    { await writer.WriteAttributeStringAsync(null, "autoPageBreaks", null, guides ? "1" : "0").ConfigureAwait(false); }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await XlsxViewWriter.WorksheetAsync(writer, settings, name, index, rightToLeft, context).ConfigureAwait(false);
            await writeSheet(writer, hyperlinks, pictures, comments).ConfigureAwait(false);
            pictures.ResolveConnectors();
            await validations.WriteAsync(writer, name, settings.AutomaticCalculation != false).ConfigureAwait(false);
            if (hyperlinks.Ranges.Count != 0)
            {
                await writer.WriteStartElementAsync(null, "hyperlinks", Main).ConfigureAwait(false);
                foreach (var range in hyperlinks.Ranges)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var link = hyperlinks.Link(range.Link);
                    await writer.WriteStartElementAsync(null, "hyperlink", Main).ConfigureAwait(false);
                    var reference = Address(range.FirstColumn, range.FirstRow);
                    if (range.FirstColumn != range.LastColumn || range.FirstRow != range.LastRow) { reference += ":" + Address(range.LastColumn, range.LastRow); }
                    await writer.WriteAttributeStringAsync(null, "ref", null, reference).ConfigureAwait(false);
                    if (link.Target is { } target) { await writer.WriteAttributeStringAsync("r", "id", Relationships, "rIdH" + Invariant(hyperlinks.TargetId(target))).ConfigureAwait(false); }
                    if (link.Location is { } location) { await writer.WriteAttributeStringAsync(null, "location", null, EscapeName(location)).ConfigureAwait(false); }
                    if (link.Tooltip is { } tooltip) { await writer.WriteAttributeStringAsync(null, "tooltip", null, EscapeName(tooltip)).ConfigureAwait(false); }
                    if (link.Display is { } display) { await writer.WriteAttributeStringAsync(null, "display", null, EscapeName(display)).ConfigureAwait(false); }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (print is not null) { await XlsxPrintWriter.FinishAsync(writer, print).ConfigureAwait(false); }
            await XlsxPrintWriter.BreaksAsync(writer, geometry, context).ConfigureAwait(false);
            if (pictures.Any)
            {
                await writer.WriteStartElementAsync(null, "drawing", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("r", "id", Relationships, "rIdDrawing").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (comments.Any)
            {
                await writer.WriteStartElementAsync(null, "legacyDrawing", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("r", "id", Relationships, "rIdNotes").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await validations.WriteExtendedAsync(writer, name).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        if (pictures.Any)
        {
            drawings.Add(index); pictures.Sort();
            await WritePartAsync("xl/drawings/drawing" + Invariant(index) + ".xml", async writer =>
            {
                await writer.WriteStartElementAsync("xdr", "wsDr", XlsxDrawingWriter.Xdr).ConfigureAwait(false);
                foreach (var placement in pictures.Placements)
                { context.CancellationToken.ThrowIfCancellationRequested(); await XlsxDrawingWriter.WriteAsync(writer, placement, styles, context).ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            if (pictures.Images.Count != 0 || pictures.ChartCount != 0)
            {
                await WritePartAsync("xl/drawings/_rels/drawing" + Invariant(index) + ".xml.rels", async writer =>
                {
                    await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
                    foreach (var image in pictures.Images)
                    { context.CancellationToken.ThrowIfCancellationRequested(); await Relationship(writer, image.Relationship, "image", "../" + image.Part).ConfigureAwait(false); }
                    if (pictures.ChartCount != 0)
                    {
                        var part = chartCount;
                        foreach (var placement in pictures.Charts())
                        { await Relationship(writer, XlsxChartWriter.RelationshipId(placement.Id), "chart", "../" + ChartPart(++part)).ConfigureAwait(false); }
                    }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
            if (pictures.ChartCount != 0)
            {
                foreach (var placement in pictures.Charts())
                {
                    var chart = (SpreadsheetChartContent)placement.Picture.Content;
                    hasCircularChart |= chart.IsCircular;
                    await WritePartAsync("xl/" + ChartPart(checked(++chartCount)), writer => XlsxChartWriter.WriteAsync(writer, chart, context)).ConfigureAwait(false);
                }
            }
        }
        if (comments.Any)
        {
            commentSheets.Add(index); comments.Sort();
            var notes = new XlsxCommentWriter(styles, context);
            await WritePartAsync("xl/comments" + Invariant(index) + ".xml", writer => notes.CommentsAsync(writer, comments)).ConfigureAwait(false);
            await WritePartAsync("xl/drawings/notes" + Invariant(index) + ".vml", writer => notes.VmlAsync(writer, comments)).ConfigureAwait(false);
        }
        if (hyperlinks.Targets.Count == 0 && !pictures.Any && !comments.Any) { return; }
        await WritePartAsync("xl/worksheets/_rels/sheet" + Invariant(index) + ".xml.rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            for (var target = 0; target < hyperlinks.Targets.Count; target++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "Relationship", PackageRelationships).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Id", null, "rIdH" + Invariant(target + 1)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Type", null, Relationships + "/hyperlink").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "TargetMode", null, "External").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Target", null, hyperlinks.Targets[target]).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (pictures.Any) { await Relationship(writer, "rIdDrawing", "drawing", "../drawings/drawing" + Invariant(index) + ".xml").ConfigureAwait(false); }
            if (comments.Any)
            {
                await Relationship(writer, "rIdComments", "comments", "../comments" + Invariant(index) + ".xml").ConfigureAwait(false);
                await Relationship(writer, "rIdNotes", "vmlDrawing", "../drawings/notes" + Invariant(index) + ".vml").ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    public async Task StartRowsAsync(XmlWriter writer, IReadOnlyList<ColumnFormat> columns)
    {
        var row = styles.Layout(StyleFamily.Row, null);
        var column = styles.Layout(StyleFamily.Column, null);
        var measuredDigitWidth = MeasuredColumnDigitWidth();
        var digitWidth = measuredDigitWidth ?? 7;
        var reportedApproximation = false;
        if (column.Optimal == true) { context.Unsupported("Automatic default column sizing has no preservation mapping."); }
        var defaultWidth = column.Width is { } defaultPoints ? ColumnWidth(defaultPoints) : null;
        if (row.Height is not null || row.Optimal is not null || defaultWidth is not null)
        {
            await writer.WriteStartElementAsync(null, "sheetFormatPr", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "defaultRowHeight", null, (row.Height ?? 15).ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false);
            if (row.Height is not null || row.Optimal is not null)
            {
                await writer.WriteAttributeStringAsync(null, "customHeight", null, row.Optimal == true ? "0" : "1").ConfigureAwait(false);
            }
            if (defaultWidth is not null) { await writer.WriteAttributeStringAsync(null, "defaultColWidth", null, defaultWidth).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (columns.Count != 0)
        {
            await writer.WriteStartElementAsync(null, "cols", Main).ConfigureAwait(false);
            foreach (var range in columns)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "col", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "min", null, Invariant(range.First)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "max", null, Invariant(range.Last)).ConfigureAwait(false);
                if (range.Hidden) { await writer.WriteAttributeStringAsync(null, "hidden", null, "1").ConfigureAwait(false); }
                // Zero keeps an inherited column hidden through default-width edits in Excel.
                // The implicit visible width uses eight digits and padding rounded up to a multiple of eight pixels.
                string width;
                if (range.Width is { } points) { width = ColumnWidth(points); }
                else if (range.Hidden) { width = "0"; }
                else { width = defaultWidth ??= QuantizedColumnWidth(8 + 8.0 / digitWidth); }
                await writer.WriteAttributeStringAsync(null, "width", null, width).ConfigureAwait(false);
                if (range.Hidden || range.Width is not null)
                {
                    await writer.WriteAttributeStringAsync(null, "customWidth", null, "1").ConfigureAwait(false);
                }
                if (range.Style is { } style) { await writer.WriteAttributeStringAsync(null, "style", null, Invariant(styles.NativeFormat(styles.ColumnFormat(style)))).ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteStartElementAsync(null, "sheetData", Main).ConfigureAwait(false);

        string ColumnWidth(double points)
        {
            if (measuredDigitWidth is null && !reportedApproximation)
            {
                context.Unsupported("Physical column widths use a 7-pixel approximation for this default cell font.");
                reportedApproximation = true;
            }
            var width = points * (96.0 / 72) / digitWidth;
            if (width > 255)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    "A column width exceeds 255 XLSX width units for the default cell font.");
            }
            return QuantizedColumnWidth(width);
        }
    }

    public async Task WriteMergesAsync(XmlWriter writer, IReadOnlyList<MergeRange> merges)
    {
        if (merges.Count == 0) { return; }
        await writer.WriteStartElementAsync(null, "mergeCells", Main).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "count", null, Invariant(merges.Count)).ConfigureAwait(false);
        foreach (var merge in merges)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "mergeCell", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "ref", null,
                Address(merge.FirstColumn, merge.FirstRow) + ":" + Address(merge.LastColumn, merge.LastRow)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public bool HasRowOutput(RowBuffer row, RowFormat format, SheetGeometry geometry)
    {
        if (format.Hidden || format.Height is not null || format.Optimal is not null || format.OutlineLevel != 0) { return true; }
        if (styles.RowFormat(format.Style) is not null) { return true; }
        foreach (var cell in row.Cells)
        {
            if (cell.Kind != CellKind.Blank || cell.Formula is not null) { return true; }
            foreach (var span in geometry.StyleSpans(cell.Column, cell.Column + cell.Repeat - 1))
            { if (styles.NativeFormat(styles.CellFormat(cell.Style, format.Style, span.Style)) != styles.NativeFormat(styles.ColumnFormat(span.Style))) { return true; } }
        }
        return false;
    }

    public async Task WriteRowsAsync(XmlWriter writer, RowBuffer row, int firstRow, int count, RowFormat format, SheetGeometry geometry)
    {
        if (count < 64 || row.Cells.Count != 0 || styles.RowFormat(format.Style) is not null)
        {
            for (var index = 0; index < count; index++)
            { await WriteRowAsync(writer, row, firstRow + index, format, geometry).ConfigureAwait(false); }
            return;
        }

        // All fields in these empty rows are invariant numbers or fixed markup.
        // Keep explicit row geometry and the attribute order of the existing output.
        const string prefix = "<row r=\"";
        var visibility = format.Hidden ? " hidden=\"1\"" : "";
        var outline = format.OutlineLevel == 0 ? "" : " outlineLevel=\"" + Invariant(format.OutlineLevel) + "\"";
        var optimal = format.Optimal == true;
        var sizing = format.Height is { } height ? " ht=\"" + height.ToString("R", CultureInfo.InvariantCulture) + "\"" : "";
        if (format.Height is not null || format.Optimal is not null)
        {
            sizing += " customHeight=\"" + (optimal ? "0" : "1") + "\"";
        }
        // Previously batched visible fixed-height rows put sizing first.
        var outlineFirst = format.Hidden || format.Height is null || optimal;
        var suffix = "\"" + visibility + (outlineFirst ? outline + sizing : sizing + outline) + " />";
        var buffer = row.GetWriteBuffer();
        var maximumRowLength = prefix.Length + SheetGeometry.MaxRows.ToString(CultureInfo.InvariantCulture).Length + suffix.Length;
        var written = 0;
        context.Cell = null;
        for (var index = 0; index < count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (buffer.Length - written < maximumRowLength)
            {
                await writer.WriteRawAsync(buffer, 0, written).ConfigureAwait(false);
                written = 0;
            }
            prefix.AsSpan().CopyTo(buffer.AsSpan(written));
            written += prefix.Length;
            _ = (firstRow + index).TryFormat(buffer.AsSpan(written), out var digits, provider: CultureInfo.InvariantCulture);
            written += digits;
            suffix.AsSpan().CopyTo(buffer.AsSpan(written));
            written += suffix.Length;
        }
        await writer.WriteRawAsync(buffer, 0, written).ConfigureAwait(false);
    }

    private async Task WriteBlankCellRunAsync(XmlWriter writer, RowBuffer row, int number, int first, int last, string nativeStyle)
    {
        // Keep the cell's explicit style. The address and style index need no XML escaping.
        const string prefix = "<c r=\"";
        var suffix = Invariant(number) + "\" s=\"" + nativeStyle + "\" />";
        var buffer = row.GetWriteBuffer();
        var maximumCellLength = prefix.Length + 3 + suffix.Length;
        var written = 0;
        for (var column = first; column <= last; column++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (buffer.Length - written < maximumCellLength)
            {
                context.Cell = Address(column - 1, number);
                await writer.WriteRawAsync(buffer, 0, written).ConfigureAwait(false);
                written = 0;
            }

            prefix.AsSpan().CopyTo(buffer.AsSpan(written));
            written += prefix.Length;
            var letters = buffer.AsSpan(written, 3);
            var position = FormatColumn(column, letters);
            letters[position..].CopyTo(letters);
            written += letters.Length - position;
            suffix.AsSpan().CopyTo(buffer.AsSpan(written));
            written += suffix.Length;
        }
        context.Cell = Address(last, number);
        await writer.WriteRawAsync(buffer, 0, written).ConfigureAwait(false);
    }

    private async Task WriteRowAsync(XmlWriter writer, RowBuffer row, int number, RowFormat format, SheetGeometry geometry)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        await writer.WriteStartElementAsync(null, "row", Main).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, Invariant(number)).ConfigureAwait(false);
        if (format.Hidden) { await writer.WriteAttributeStringAsync(null, "hidden", null, "1").ConfigureAwait(false); }
        if (format.OutlineLevel != 0)
        { await writer.WriteAttributeStringAsync(null, "outlineLevel", null, Invariant(format.OutlineLevel)).ConfigureAwait(false); }
        if (format.Height is { } height)
        {
            await writer.WriteAttributeStringAsync(null, "ht", null, height.ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false);
        }
        if (format.Height is not null || format.Optimal is not null)
        {
            await writer.WriteAttributeStringAsync(null, "customHeight", null, format.Optimal == true ? "0" : "1").ConfigureAwait(false);
        }
        var rowStyle = styles.RowFormat(format.Style);
        if (rowStyle is { } nativeRow)
        {
            await writer.WriteAttributeStringAsync(null, "s", null, Invariant(styles.NativeFormat(nativeRow))).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "customFormat", null, "1").ConfigureAwait(false);
        }
        var nextColumn = 1;
        foreach (var cell in row.Cells)
        {
            await Gap(nextColumn, cell.Column - 1).ConfigureAwait(false);
            nextColumn = cell.Column + cell.Repeat;
            if (cell.Kind == CellKind.Blank && cell.Formula is null)
            {
                foreach (var span in geometry.StyleSpans(cell.Column, nextColumn - 1))
                {
                    var effective = styles.CellFormat(cell.Style, format.Style, span.Style);
                    if (styles.NativeFormat(effective) != styles.NativeFormat(rowStyle ?? styles.ColumnFormat(span.Style)))
                    { await Blank(span.First, span.Last, effective).ConfigureAwait(false); }
                }
                continue;
            }
            var multiline = cell.Kind == CellKind.String && cell.Value.Contains('\n');
            for (var repeat = 0; repeat < cell.Repeat; repeat++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var address = Address(cell.Column + repeat, number);
                context.Cell = address;
                await writer.WriteStartElementAsync(null, "c", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
                if (cell.Formula is { } formulaMetadata && formulaMetadata.WorksheetFeatures.HasFlag(WorksheetFormulaFeatures.DynamicArrays))
                { await writer.WriteAttributeStringAsync(null, "cm", null, "1").ConfigureAwait(false); }
                var columnStyle = geometry.ColumnStyle(cell.Column + repeat);
                var style = styles.CellFormat(cell.Style, format.Style, columnStyle);
                style = styles.AlignmentStyle(style, cell.Kind, cell.Formula is not null);
                style = styles.ValueStyle(style, cell.Kind, cell.Currency, cell.Value, formulas.Date1904);
                style = styles.ScalarFontStyle(style, cell.Kind, cell.Formula is not null);
                if (format.Style is null && cell.Style is { } own
                    && (cell.Formula is null && (cell.Kind is CellKind.Number or CellKind.Date or CellKind.Percentage
                            || cell.Kind == CellKind.Currency && cell.Currency == "USD")
                        || cell.Kind == CellKind.Number && cell.Formula is { LocalReferenceArithmetic: true }))
                { style = styles.ExplicitNamedNumberFont(own, columnStyle, style, cell.Kind, cell.Formula is not null); }
                if (format.Style is null && (cell.Style ?? columnStyle) is { } audOwner
                    && cell.Kind == CellKind.Currency && cell.Currency == "AUD")
                { style = styles.InheritNamedAustralianDollarPicture(audOwner, style); }
                if (multiline) { style = styles.MultilineStyle(style); }
                // The complete property cascade is serialized as a native cell format.
                await writer.WriteAttributeStringAsync(null, "s", null, Invariant(styles.NativeFormat(style))).ConfigureAwait(false);
                if (cell.Kind == CellKind.Blank)
                {
                    await Formula().ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                    continue;
                }
                await writer.WriteAttributeStringAsync(null, "t", null, cell.Kind switch
                {
                    CellKind.String => cell.Formula is null ? "inlineStr" : "str", CellKind.Boolean => "b", CellKind.Error => "e", _ => "n"
                }).ConfigureAwait(false);
                await Formula().ConfigureAwait(false);
                if (cell.Kind == CellKind.String && cell.Formula is null)
                {
                    await writer.WriteStartElementAsync(null, "is", Main).ConfigureAwait(false);
                    if (!XlsxRichText.Required(cell.Value, cell.Runs, styles, style, context)) { await Text(cell.Value).ConfigureAwait(false); }
                    else
                    {
                        var previous = TextScript.Latin;
                        if (cell.Runs.Count == 0)
                        { _ = await XlsxRichText.WriteAsync(writer, cell.Value, 0, cell.Value.Length, styles.CellFonts(style), previous, styles.HasScriptFonts, context).ConfigureAwait(false); }
                        else
                        {
                            foreach (var run in cell.Runs)
                            {
                                context.CancellationToken.ThrowIfCancellationRequested();
                                previous = await XlsxRichText.WriteAsync(writer, cell.Value, run.Start, run.Length, styles.RunFonts(style, run.Font), previous, styles.HasScriptFonts, context).ConfigureAwait(false);
                            }
                        }
                    }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                else
                {
                    await writer.WriteStartElementAsync(null, "v", Main).ConfigureAwait(false);
                    if (cell.Kind == CellKind.String) { await WriteTextAsync(writer, cell.Value).ConfigureAwait(false); }
                    else { await writer.WriteStringAsync(cell.Value).ConfigureAwait(false); }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                if (cell.SourceValue is { } sourceValue)
                {
                    // Native numeric cells and number formats cannot retain all ODF scalar
                    // types/units or exact temporal fractions. Keep that source data as well.
                    await writer.WriteStartElementAsync(null, "extLst", Main).ConfigureAwait(false);
                    await writer.WriteStartElementAsync(null, "ext", Main).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "uri", null, "urn:lokad:odsoox:source-scalar:1").ConfigureAwait(false);
                    await writer.WriteStartElementAsync("odf", "scalar", "urn:lokad:odsoox:source-data:1").ConfigureAwait(false);
                    var type = cell.Kind switch { CellKind.Date or CellKind.DateTime => "date", CellKind.Time => "time", CellKind.Percentage => "percentage", _ => "currency" };
                    await writer.WriteAttributeStringAsync("office", "value-type", OdfPackage.Office, type).ConfigureAwait(false);
                    var attribute = cell.Kind switch { CellKind.Date or CellKind.DateTime => "date-value", CellKind.Time => "time-value", _ => "value" };
                    await writer.WriteAttributeStringAsync("office", attribute, OdfPackage.Office, sourceValue).ConfigureAwait(false);
                    if (cell.Currency is { } currency) { await writer.WriteAttributeStringAsync("office", "currency", OdfPackage.Office, currency).ConfigureAwait(false); }
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);

                async Task Formula()
                {
                    if (cell.Formula is not { } formula) { return; }
                    await writer.WriteStartElementAsync(null, "f", Main).ConfigureAwait(false);
                    if (formula.Array)
                    {
                        await writer.WriteAttributeStringAsync(null, "t", null, "array").ConfigureAwait(false);
                        var reference = formula.Matrix is { SpansCells: true } matrix
                            ? address + ":" + Address(cell.Column + repeat + matrix.Columns - 1, number + matrix.Rows - 1)
                            : address;
                        await writer.WriteAttributeStringAsync(null, "ref", null, reference).ConfigureAwait(false);
                    }
                    if (formula.Recalculate) { await writer.WriteAttributeStringAsync(null, "ca", null, "1").ConfigureAwait(false); }
                    await WriteTextAsync(writer, formula.Expression).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
            }
        }
        await Gap(nextColumn, SheetGeometry.MaxColumns).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        context.Cell = null;

        async Task Gap(int first, int last)
        {
            if (rowStyle is null || first > last) { return; }
            foreach (var span in geometry.StyleSpans(first, last))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var effective = styles.CellFormat(null, format.Style, span.Style);
                if (styles.NativeFormat(effective) != styles.NativeFormat(rowStyle.Value)) { await Blank(span.First, span.Last, effective).ConfigureAwait(false); }
            }
        }
        async Task Blank(int first, int last, int style)
        {
            var nativeStyle = Invariant(styles.NativeFormat(style));
            if (last - first + 1 >= 64)
            {
                await WriteBlankCellRunAsync(writer, row, number, first, last, nativeStyle).ConfigureAwait(false);
                return;
            }

            for (var column = first; column <= last; column++)
            {
                context.CancellationToken.ThrowIfCancellationRequested(); var address = Address(column, number); context.Cell = address;
                await writer.WriteStartElementAsync(null, "c", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "s", null, nativeStyle).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        async Task Text(string value)
        {
            await writer.WriteStartElementAsync(null, "t", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
            await WriteTextAsync(writer, value).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    public async Task FinishPartsAsync(SpreadsheetValidations validations)
    {
        context.Sheet = null;
        context.Cell = null;
        await images.WriteReferencedThumbnailAsync(archive, "xl").ConfigureAwait(false);
        var authoredSheets = workbook.Names.Count;
        var validationSources = validations.PrepareSources(workbook);
        var sheets = workbook.Names;
        int? codePointSheet = null;
        if (formulas.UsesNumberCodePoints || validations.UsesNumberCodePoints)
        {
            var candidate = 1;
            codePointSheet = workbook.AddAuxiliary(NumberCodePoints.SheetPrefix, ref candidate);
            context.Sheet = null;
        }
        var offsetAnchorSheet = formulas.BindNameReferences(authoredSheets, validations.OffsetListNames(), validations.DirectNameOperands());
        int? namedSelectorSheet = null;
        if (formulas.NamedSelectorBindings.Count != 0)
        {
            var candidate = 1;
            namedSelectorSheet = workbook.AddAuxiliary(SpreadsheetFormulas.NamedSelectorSheetPrefix, ref candidate);
            context.Sheet = null;
        }
        var worksheetFeatures = formulas.WorksheetFeatures | validations.WorksheetFeatures;
        var usesDynamicArrays = validations.HasRectangularProjections || validations.HasTypedForeignSpills
            || worksheetFeatures.HasFlag(WorksheetFormulaFeatures.DynamicArrays);
        int? addressSheet = null;
        if (worksheetFeatures.HasFlag(WorksheetFormulaFeatures.SheetAddresses))
        {
            if (authoredSheets > SheetGeometry.MaxRows)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "CELL addresses exceed the XLSX worksheet lookup row bound."); }
            var candidate = 1;
            addressSheet = workbook.AddAuxiliary(SheetAddressLookup.SheetPrefix, ref candidate);
            context.Sheet = null;
        }
        var generatedSheetCount = sheets.Count - authoredSheets;
        var needsIndices = worksheetFeatures.HasFlag(WorksheetFormulaFeatures.SheetIndices);
        var indices = needsIndices && generatedSheetCount != 0 ? new GeneratedSheetIndices(sheets, authoredSheets, context) : null;
        foreach (var source in validationSources)
        {
            await WritePartAsync("xl/worksheets/sheet" + Invariant(source.Index) + ".xml",
                writer => validations.WriteSourceAsync(writer, source, source.Index == authoredSheets + 1 ? indices : null)).ConfigureAwait(false);
        }
        if (codePointSheet is { } codePointIndex)
        {
            await WritePartAsync("xl/worksheets/sheet" + Invariant(codePointIndex) + ".xml",
                writer => NumberCodePoints.WriteAsync(writer, context, codePointIndex == authoredSheets + 1 ? indices : null)).ConfigureAwait(false);
        }
        if (offsetAnchorSheet is int offsetIndex)
        {
            await WritePartAsync("xl/worksheets/sheet" + Invariant(offsetIndex) + ".xml", async writer =>
            {
                await writer.WriteStartElementAsync(null, "worksheet", Main).ConfigureAwait(false);
                await writer.WriteStartElementAsync(null, "sheetData", Main).ConfigureAwait(false);
                if (indices is not null && offsetIndex == authoredSheets + 1)
                { await indices.WriteRemainingRowsAsync(writer, 0).ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        if (namedSelectorSheet is int selectorIndex)
        {
            await WritePartAsync("xl/worksheets/sheet" + Invariant(selectorIndex) + ".xml",
                writer => WriteNamedSelectorPositionsAsync(writer, selectorIndex == authoredSheets + 1 ? indices : null)).ConfigureAwait(false);
        }
        if (addressSheet is int addressIndex)
        {
            await WritePartAsync("xl/worksheets/sheet" + Invariant(addressIndex) + ".xml",
                writer => SheetAddressLookup.WriteAsync(writer, sheets, authoredSheets, context,
                    addressIndex == authoredSheets + 1 ? indices : null)).ConfigureAwait(false);
        }
        await WritePartAsync("xl/workbook.xml", async writer =>
        {
            await writer.WriteStartElementAsync(null, "workbook", Main).ConfigureAwait(false);
            if (settings.ReadOnlyRecommended || settings.ModifyPasswordHash != 0)
            {
                await writer.WriteStartElementAsync(null, "fileSharing", Main).ConfigureAwait(false);
                if (settings.ReadOnlyRecommended)
                { await writer.WriteAttributeStringAsync(null, "readOnlyRecommended", null, "1").ConfigureAwait(false); }
                if (settings.ModifyPasswordHash != 0)
                {
                    // Office requires this label with a legacy verifier. Calc's
                    // settings supply no reservation identity; never use host user data.
                    await writer.WriteAttributeStringAsync(null, "userName", null, "Unknown").ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "reservationPassword", null, settings.ModifyPasswordHash.ToString("X4", CultureInfo.InvariantCulture)).ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteStartElementAsync(null, "workbookPr", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "date1904", null, formulas.Date1904 ? "1" : "0").ConfigureAwait(false);
            if (settings.WorkbookCodeName is { } codeName) { await writer.WriteAttributeStringAsync(null, "codeName", null, codeName).ConfigureAwait(false); }
            if (settings.LinkUpdate is { } update)
            {
                var value = update switch
                {
                    SpreadsheetLinkUpdate.Application => "userSet", SpreadsheetLinkUpdate.Never => "never", SpreadsheetLinkUpdate.Always => "always",
                    _ => throw new InvalidOperationException("The link-update policy is not mapped.")
                };
                await writer.WriteAttributeStringAsync(null, "updateLinks", null, value).ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await XlsxViewWriter.WorkbookAsync(writer, settings, workbook, context).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "sheets", Main).ConfigureAwait(false);
            for (var index = 0; index < sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "sheet", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, EscapeName(sheets[index])).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "sheetId", null, Invariant(index + 1)).ConfigureAwait(false);
                if (index >= authoredSheets) { await writer.WriteAttributeStringAsync(null, "state", null, "veryHidden").ConfigureAwait(false); }
                else if (workbook.IsHidden(index + 1)) { await writer.WriteAttributeStringAsync(null, "state", null, "hidden").ConfigureAwait(false); }
                await writer.WriteAttributeStringAsync("r", "id", Relationships, "rId" + Invariant(index + 1)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            var definitionsStarted = false;
            foreach (var definition in formulas.Definitions)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!definitionsStarted)
                {
                    await writer.WriteStartElementAsync(null, "definedNames", Main).ConfigureAwait(false);
                    definitionsStarted = true;
                }
                await writer.WriteStartElementAsync(null, "definedName", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, EscapeName(definition.Name)).ConfigureAwait(false);
                if (definition.Sheet is { } sheet) { await writer.WriteAttributeStringAsync(null, "localSheetId", null, Invariant(sheet)).ConfigureAwait(false); }
                await WriteTextAsync(writer, definition.Expression).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            foreach (var definition in validations.NameDefinitions(workbook))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!definitionsStarted) { await writer.WriteStartElementAsync(null, "definedNames", Main).ConfigureAwait(false); definitionsStarted = true; }
                await writer.WriteStartElementAsync(null, "definedName", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, definition.Name).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "hidden", null, "1").ConfigureAwait(false);
                if (definition.Sheet is { } scope) { await writer.WriteAttributeStringAsync(null, "localSheetId", null, Invariant(scope)).ConfigureAwait(false); }
                await WriteTextAsync(writer, definition.Expression).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            foreach (var alias in formulas.OffsetAnchorAliases)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await WriteGeneratedNameAsync(alias.Name, alias.Expression, alias.Sheet).ConfigureAwait(false);
            }
            if (namedSelectorSheet is int selectorSheet)
            {
                var prefix = OpenFormula.QuoteSheet(sheets[selectorSheet - 1]) + "!";
                for (var index = 0; index < formulas.NamedSelectorBindings.Count; index++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var column = SelectorPositionColumn(index / SheetGeometry.MaxRows);
                    var row = index % SheetGeometry.MaxRows + 1;
                    await WriteGeneratedNameAsync(formulas.NamedSelectorBindings[index].Name,
                        prefix + "$" + ColumnName(column) + "$" + Invariant(row), null).ConfigureAwait(false);
                }
            }
            foreach (var alias in formulas.WorkbookRangeAliases)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var sheet = workbook.IndexOfSheet(alias.Worksheet);
                if (sheet < 0) { context.Invalid("A qualified database name refers to an absent worksheet."); }
                await WriteGeneratedNameAsync(alias.Name, alias.Target, sheet).ConfigureAwait(false);
            }
            if (codePointSheet is { } numberSheet)
            {
                var range = OpenFormula.QuoteSheet(sheets[numberSheet - 1]) + "!$A$1:$A$" + Invariant(NumberCodePoints.Rows);
                await WriteGeneratedNameAsync(NumberCodePoints.DefinedName, range, null).ConfigureAwait(false);
            }
            if (worksheetFeatures.HasFlag(WorksheetFormulaFeatures.WorkbookCount))
            { await WriteGeneratedNameAsync(OpenFormula.GeneratedSheetCountName, Invariant(generatedSheetCount), null).ConfigureAwait(false); }
            if (needsIndices)
            {
                var range = indices is null ? "0" : OpenFormula.QuoteSheet(sheets[authoredSheets]) + "!$B$1:$B$" + Invariant(generatedSheetCount);
                await WriteGeneratedNameAsync(OpenFormula.GeneratedSheetIndicesName, range, null).ConfigureAwait(false);
            }
            if (addressSheet is int sheetIndex)
            {
                var name = OpenFormula.QuoteSheet(sheets[sheetIndex - 1]);
                var lastRow = Invariant(authoredSheets);
                await WriteGeneratedNameAsync(SheetAddressLookup.PositionsName, name + "!$A$1:$A$" + lastRow, null).ConfigureAwait(false);
                await WriteGeneratedNameAsync(SheetAddressLookup.QualifiersName, name + "!$C$1:$C$" + lastRow, null).ConfigureAwait(false);
            }

            for (var index = 0; index < sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!workbook.TryGetPrintTitles(index + 1, out var titles)) { continue; }
                if (!definitionsStarted)
                {
                    await writer.WriteStartElementAsync(null, "definedNames", Main).ConfigureAwait(false);
                    definitionsStarted = true;
                }
                var name = "'" + sheets[index].Replace("'", "''", StringComparison.Ordinal) + "'!";
                var ranges = new List<string>(2);
                if (titles.Rows is { } rows) { ranges.Add(name + "$" + Invariant(rows.First) + ":$" + Invariant(rows.Last)); }
                if (titles.Columns is { } columns) { ranges.Add(name + "$" + ColumnName(columns.First) + ":$" + ColumnName(columns.Last)); }
                await writer.WriteStartElementAsync(null, "definedName", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, "_xlnm.Print_Titles").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "localSheetId", null, Invariant(index)).ConfigureAwait(false);
                await WriteTextAsync(writer, string.Join(',', ranges)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            for (var index = 0; index < sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (workbook.PrintArea(index + 1) is not { } area) { continue; }
                if (!definitionsStarted) { await writer.WriteStartElementAsync(null, "definedNames", Main).ConfigureAwait(false); definitionsStarted = true; }
                await writer.WriteStartElementAsync(null, "definedName", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, "_xlnm.Print_Area").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "localSheetId", null, Invariant(index)).ConfigureAwait(false);
                await WriteTextAsync(writer, area).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (definitionsStarted) { await writer.WriteEndElementAsync().ConfigureAwait(false); }
            if (formulas.HasCells || namedSelectorSheet.HasValue || addressSheet.HasValue
                || validations.HasRectangularProjections || validations.HasTypedForeignLists || settings.AutomaticCalculation is not null)
            {
                var automatic = settings.AutomaticCalculation != false;
                await writer.WriteStartElementAsync(null, "calcPr", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "calcMode", null, automatic ? "auto" : "manual").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "fullCalcOnLoad", null, automatic ? "1" : "0").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "forceFullCalc", null, automatic ? "1" : "0").ConfigureAwait(false);
                if (!automatic) { await writer.WriteAttributeStringAsync(null, "calcOnSave", null, "0").ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (settings.Viewport.Range is { } viewport)
            {
                await writer.WriteStartElementAsync(null, "oleSize", Main).ConfigureAwait(false);
                var reference = Address(viewport.FirstColumn, viewport.FirstRow) + ":" + Address(viewport.LastColumn, viewport.LastRow);
                await writer.WriteAttributeStringAsync(null, "ref", null, reference).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (formulas.NeedsUnicodeTextPositions || settings.StringReferences != StringReferenceSyntax.Unspecified)
            {
                await writer.WriteStartElementAsync(null, "extLst", Main).ConfigureAwait(false);
                if (formulas.NeedsUnicodeTextPositions)
                {
                    const string compatibility = "http://schemas.microsoft.com/office/spreadsheetml/2024/workbookCompatibilityVersion";
                    await writer.WriteStartElementAsync(null, "ext", Main).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "uri", null, "{D14903EA-33C4-47F7-8F05-3474C54BE107}").ConfigureAwait(false);
                    await writer.WriteStartElementAsync("xlwcv", "version", compatibility).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "setVersion", null, "2").ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                if (settings.StringReferences != StringReferenceSyntax.Unspecified)
                {
                    var syntax = settings.StringReferences.ToString();
                    const string calc = "http://schemas.libreoffice.org/";
                    await writer.WriteStartElementAsync(null, "ext", Main).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync("xmlns", "loext", null, calc).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "uri", null, "{7626C862-2A13-11E5-B345-FEFF819CDC9F}").ConfigureAwait(false);
                    await writer.WriteStartElementAsync("loext", "extCalcPr", calc).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync(null, "stringRefSyntax", null, syntax).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);

            async Task WriteGeneratedNameAsync(string name, string expression, int? sheet)
            {
                if (!definitionsStarted) { await writer.WriteStartElementAsync(null, "definedNames", Main).ConfigureAwait(false); definitionsStarted = true; }
                await writer.WriteStartElementAsync(null, "definedName", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, name).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "hidden", null, "1").ConfigureAwait(false);
                if (sheet is int scope) { await writer.WriteAttributeStringAsync(null, "localSheetId", null, Invariant(scope)).ConfigureAwait(false); }
                await WriteTextAsync(writer, expression).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await WritePartAsync("xl/styles.xml", new XlsxStyleWriter(styles, context).WriteAsync).ConfigureAwait(false);
        if (usesDynamicArrays)
        { await WritePartAsync("xl/metadata.xml", SpreadsheetValidations.WriteProjectionMetadataAsync).ConfigureAwait(false); }
        foreach (var part in properties.Parts)
        {
            await WritePartAsync("docProps/" + part.Name + ".xml", writer => properties.WriteAsync(writer, part.Name)).ConfigureAwait(false);
        }
        await rdf.WritePartsAsync(WritePartAsync).ConfigureAwait(false);
        var theme = styles.Theme ?? (hasCircularChart ? CircularChartTheme : null);
        if (theme is not null) { await WritePartAsync("xl/theme/theme1.xml", theme.WriteAsync).ConfigureAwait(false); }
        await WritePartAsync("xl/_rels/workbook.xml.rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            for (var index = 1; index <= sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Relationship(writer, "rId" + Invariant(index), "worksheet", "worksheets/sheet" + Invariant(index) + ".xml").ConfigureAwait(false);
            }
            await Relationship(writer, "rIdStyles", "styles", "styles.xml").ConfigureAwait(false);
            if (usesDynamicArrays)
            { await Relationship(writer, "rIdSheetMetadata", "sheetMetadata", "metadata.xml").ConfigureAwait(false); }
            if (theme is not null) { await DocumentTheme.WriteRelationshipAsync(writer).ConfigureAwait(false); }
            await rdf.WriteRelationshipAsync(writer).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WritePartAsync("_rels/.rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            await Relationship(writer, "rId1", "officeDocument", "xl/workbook.xml").ConfigureAwait(false);
            foreach (var part in properties.Parts)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "Relationship", PackageRelationships).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Id", null, "rIdProperties" + part.Name).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Type", null, part.Relationship).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "Target", null, "docProps/" + part.Name + ".xml").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await images.WriteThumbnailRelationshipAsync(writer).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WritePartAsync("[Content_Types].xml", async writer =>
        {
            const string types = "http://schemas.openxmlformats.org/package/2006/content-types";
            await writer.WriteStartElementAsync(null, "Types", types).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "Default", types).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "Extension", null, "rels").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "ContentType", null, "application/vnd.openxmlformats-package.relationships+xml").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "Default", types).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "Extension", null, "xml").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "ContentType", null, "application/xml").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await Override("/xl/workbook.xml", "sheet").ConfigureAwait(false);
            await Override("/xl/styles.xml", "styles").ConfigureAwait(false);
            if (usesDynamicArrays) { await Override("/xl/metadata.xml", "sheetMetadata").ConfigureAwait(false); }
            await rdf.WriteContentTypesAsync(writer).ConfigureAwait(false);
            if (theme is not null) { await DocumentTheme.WriteContentTypeAsync(writer, "xl").ConfigureAwait(false); }
            foreach (var part in properties.Parts)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "Override", types).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, "/docProps/" + part.Name + ".xml").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "ContentType", null, part.ContentType).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            for (var index = 1; index <= sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Override("/xl/worksheets/sheet" + Invariant(index) + ".xml", "worksheet").ConfigureAwait(false);
            }
            foreach (var index in drawings)
            { context.CancellationToken.ThrowIfCancellationRequested(); await Override("/xl/drawings/drawing" + Invariant(index) + ".xml", "drawing").ConfigureAwait(false); }
            for (var index = 1; index <= chartCount; index++)
            { context.CancellationToken.ThrowIfCancellationRequested(); await Override("/xl/" + ChartPart(index), "chart").ConfigureAwait(false); }
            foreach (var index in commentSheets)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Override("/xl/comments" + Invariant(index) + ".xml", "comments").ConfigureAwait(false);
                await Override("/xl/drawings/notes" + Invariant(index) + ".vml", "vml").ConfigureAwait(false);
            }
            await images.WriteThumbnailContentTypeAsync(writer).ConfigureAwait(false);
            foreach (var image in images.Parts)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "Override", types).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, "/xl/" + image.Part).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "ContentType", null, image.Media).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);

            async Task Override(string part, string kind)
            {
                await writer.WriteStartElementAsync(null, "Override", types).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, part).ConfigureAwait(false);
                var mime = kind == "sheet" ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"
                    : kind == "drawing" ? "application/vnd.openxmlformats-officedocument.drawing+xml"
                    : kind == "chart" ? "application/vnd.openxmlformats-officedocument.drawingml.chart+xml"
                    : kind == "vml" ? "application/vnd.openxmlformats-officedocument.vmlDrawing"
                    : "application/vnd.openxmlformats-officedocument.spreadsheetml." + kind + "+xml";
                await writer.WriteAttributeStringAsync(null, "ContentType", null, mime).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    private async Task WriteNamedSelectorPositionsAsync(XmlWriter writer, GeneratedSheetIndices? indices)
    {
        var bindings = formulas.NamedSelectorBindings;
        var rows = Math.Min(bindings.Count, SheetGeometry.MaxRows);
        await writer.WriteStartElementAsync(null, "worksheet", Main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "sheetData", Main).ConfigureAwait(false);
        for (var row = 1; row <= rows; row++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var rowText = Invariant(row);
            await writer.WriteStartElementAsync(null, "row", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, rowText).ConfigureAwait(false);
            for (long index = row - 1; index < bindings.Count; index += SheetGeometry.MaxRows)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var column = SelectorPositionColumn((int)(index / SheetGeometry.MaxRows));
                await writer.WriteStartElementAsync(null, "c", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "r", null, ColumnName(column) + rowText).ConfigureAwait(false);
                await writer.WriteStartElementAsync(null, "f", Main).ConfigureAwait(false);
                await WriteTextAsync(writer, bindings[(int)index].Expression).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await writer.WriteElementStringAsync(null, "v", Main, "0").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                if (column == 1 && indices is not null) { await indices.WriteCellAsync(writer, row).ConfigureAwait(false); }
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (indices is not null) { await indices.WriteRemainingRowsAsync(writer, rows).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    // Column B is reserved for the authored sheet index formulas.
    private static int SelectorPositionColumn(int block) => block == 0 ? 1 : block + 2;

    private static string ChartPart(int index) => "charts/chart" + Invariant(index) + ".xml";

    private async Task WritePartAsync(string name, Func<XmlWriter, Task> write)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        context.Part = name;
        using var partMemory = context.Reserve(budget, 192 * 1024);
        await using var stream = await archive.OpenPartAsync(name).ConfigureAwait(false);
        await using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false, Indent = false,
            NewLineHandling = NewLineHandling.Entitize
        });
        await writer.WriteStartDocumentAsync().ConfigureAwait(false);
        await write(writer).ConfigureAwait(false);
        await writer.WriteEndDocumentAsync().ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);
    }

    private static async Task Relationship(XmlWriter writer, string id, string type, string target)
    {
        await writer.WriteStartElementAsync(null, "Relationship", PackageRelationships).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Id", null, id).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Type", null, Relationships + "/" + type).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Target", null, target).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    internal static async Task WriteTextAsync(XmlWriter writer, string value)
    {
        var start = 0;
        for (var index = 0; index < value.Length; index++)
        {
            var escape = LooksLikeTextEscape(value.AsSpan(index));
            if (value[index] != '\r' && !escape) { continue; }
            if (index > start) { await writer.WriteStringAsync(value[start..index]).ConfigureAwait(false); }
            await writer.WriteStringAsync(escape ? "_x005F_" : "_x000D_").ConfigureAwait(false);
            start = index + 1;
        }
        if (start == 0) { await writer.WriteStringAsync(value).ConfigureAwait(false); }
        else if (start < value.Length) { await writer.WriteStringAsync(value[start..]).ConfigureAwait(false); }
    }

    internal static string EscapeName(string value)
    {
        var result = new StringBuilder();
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] is '\r' or '\n' or '\t')
            {
                result.Append(value[index] switch { '\r' => "_x000D_", '\n' => "_x000A_", _ => "_x0009_" });
            }
            else if (LooksLikeTextEscape(value.AsSpan(index)))
            {
                result.Append("_x005F_");
            }
            else { result.Append(value[index]); }
        }
        return result.ToString();
    }

    internal static bool LooksLikeTextEscape(ReadOnlySpan<char> value) =>
        value.Length >= 7 && value[0] == '_' && value[1] == 'x' && value[6] == '_'
        && value.Slice(2, 4).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    public static string Address(int column, int row)
    {
        Span<char> letters = stackalloc char[3];
        var position = FormatColumn(column, letters);
        return string.Concat(letters[position..], row.ToString(CultureInfo.InvariantCulture));
    }

    internal static string ColumnName(int column)
    {
        Span<char> letters = stackalloc char[3];
        var position = FormatColumn(column, letters);
        return new string(letters[position..]);
    }

    private static int FormatColumn(int column, Span<char> letters)
    {
        var position = letters.Length;
        do { column--; letters[--position] = (char)('A' + column % 26); column /= 26; } while (column > 0);
        return position;
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string QuantizedColumnWidth(double width) =>
        (Math.Floor(width * 256) / 256).ToString("R", CultureInfo.InvariantCulture);

    private int? MeasuredColumnDigitWidth()
    {
        // Excel uses the default cell font for widths, even when a named Normal style differs.
        var font = styles.Fonts[styles.CellFont(0)];
        if (font.Bold || font.Italic) { return null; }
        // Maximum digit advances in pixels at 96 DPI.
        return (font.Name, font.Size) switch
        {
            ("Arial", 10) or ("Calibri", 11) or ("Times New Roman", 11) => 7,
            ("Aptos", 11) or ("Verdana", 10) => 8,
            ("Arial", 12) => 9,
            _ => null
        };
    }
}
