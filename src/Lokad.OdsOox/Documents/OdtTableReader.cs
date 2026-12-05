using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct TableCellLayout(bool VerticallyAligned, bool SupportsNamedIndents, long NamedTabWidth, long Width, long Height);

internal sealed class OdtTableReader(DocumentTableStyles styles, bool stylesDocument, int availableWidth, int namedIndentBodyWidth,
    DocumentRevisions? revisions, bool? rowHeightIncludesBorders,
    IMemoryBudget budget, ConversionContext context)
{
    private const string Table = OdfPackage.Table;
    private readonly List<WordTableColumn> columns = [];
    private readonly Merge?[] merges = new Merge?[63];
    private IReadOnlyList<int?> widths = [];
    private long rowNumber;
    public bool HasCellShading { get; private set; }
    public bool HasTableOrRowFillInCells { get; private set; }
    public bool HasUnqualifiedRowHeightPolicy { get; private set; }

    public async Task WriteAsync(XmlPart xml, XmlWriter writer,
        Func<XmlPart, XmlWriter, WordStyleFormat, TableCellLayout, bool, bool, Task> cellContent,
        Func<XmlWriter, WordStyleFormat, bool, bool, Task> emptyCell, bool suppressIdentities)
    {
        using var memory = context.Reserve(budget, 64 * 1024);
        var name = xml.Reader.GetAttribute("name", Table);
        var format = styles.Find(DocumentTableFamily.Table, xml.Reader.GetAttribute("style-name", Table), stylesDocument);
        var precedingBorders = rowHeightIncludesBorders.HasValue && styles.HasVisibleBorders ? new WordBorder?[63] : null;
        using var borderRows = format.CollapsingBorders == true && styles.HasVisibleBorders ? new WordTableBorderRows(writer, format, budget, context) : null;
        xml.CheckAttributes((Table, "name"), (Table, "style-name"));
        var depth = xml.Reader.Depth;
        var opened = false;
        var tableWidth = 0L;
        var gridFits = false;
        var namedIndentGrid = false;
        var bodyRows = false;
        int? headerDepth = null;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var reader = xml.Reader;
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (reader.Depth == depth) { break; }
                    if (reader.Depth == headerDepth) { headerDepth = null; }
                }
                else if (xml.Is(Table, "table-column"))
                {
                    if (opened) { context.Invalid("Table columns must precede rows."); }
                    var count = (int)Count(xml, "number-columns-repeated", 63);
                    if (count > 63 - columns.Count) { Limit("Word tables support at most 63 columns."); }
                    var column = new WordTableColumn(styles.Find(DocumentTableFamily.Column, reader.GetAttribute("style-name", Table), stylesDocument),
                        styles.Explicit(DocumentTableFamily.Cell, reader.GetAttribute("default-cell-style-name", Table), stylesDocument));
                    xml.CheckAttributes((Table, "number-columns-repeated"), (Table, "style-name"), (Table, "default-cell-style-name"));
                    for (var index = 0; index < count; index++) { columns.Add(column); }
                    await EmptyTokenAsync(xml).ConfigureAwait(false);
                }
                else if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == Table
                    && reader.LocalName is "table-columns" or "table-column-group" or "table-rows" or "table-row-group" or "table-header-rows")
                {
                    xml.CheckAttributes();
                    if (reader.LocalName == "table-header-rows" && !reader.IsEmptyElement) { headerDepth = reader.Depth; }
                }
                else if (xml.Is(Table, "table-row"))
                {
                    if (!opened)
                    {
                        if (columns.Count == 0) { context.Invalid("A text table must declare its columns."); }
                        widths = Widths(format);
                        var tableInset = format.LeftMargin.GetValueOrDefault();
                        namedIndentGrid = format.Width is > 0 && format.PercentWidth is null
                            && (columns.Count == 1 && widths[0] == format.Width && format.Alignment is "left" or "center"
                                || columns.Count > 1 && (format.Alignment == "center"
                                    || format.Alignment == "left" && tableInset >= 0
                                        && format.Width.Value + (long)tableInset <= namedIndentBodyWidth
                                    || format.Alignment == "right" && tableInset == 0
                                        && format.Width.Value <= namedIndentBodyWidth)
                                    && columns.All(column => column.Format is { Width: > 0, RelativeColumn: null })
                                    && widths.Sum(width => (long)width.GetValueOrDefault()) == format.Width);
                        if (availableWidth > 0)
                        {
                            var space = Math.Max(0, availableWidth - Math.Max(0, format.LeftMargin ?? 0));
                            tableWidth = format.PercentWidth is { } percent ? space * (long)percent / 5000 : format.Width ?? space;
                            gridFits = tableWidth <= space && widths.All(width => width is > 0)
                                && widths.Sum(width => (long)(width ?? 0)) <= tableWidth;
                            tableWidth = Math.Min(space, tableWidth);
                        }
                        await WordTableWriter.StartAsync(writer, styles.Instance(name), name, format, widths).ConfigureAwait(false);
                        opened = true;
                    }
                    var header = headerDepth is not null;
                    if (header && bodyRows) { context.Unsupported("Native repeated table headers must form an initial contiguous row prefix; later header rows retain content without header behavior."); header = false; }
                    bodyRows |= !header;
                    var repeat = Count(xml, "number-rows-repeated", uint.MaxValue);
                    var rowFormat = styles.Find(DocumentTableFamily.Row, reader.GetAttribute("style-name", Table), stylesDocument);
                    WordRevision? revision = null;
                    if (rowFormat.TextChangesOnly == false)
                    {
                        if (revisions is not null && repeat == 1 && headerDepth is null && !suppressIdentities
                            && !merges.Any(merge => merge is not null && merge.EndRow >= rowNumber))
                        { revision = revisions.TableRowRevision(xml.Position, columns.Count); }
                        if (revision is null)
                        { context.Unsupported("This Writer table row has no qualified structural revision mapping. Lossy conversion retains the row and supported cell text history."); }
                    }
                    if (repeat == 1) { await EmitRowAsync(xml, rowFormat, header, false, suppressIdentities, revision).ConfigureAwait(false); }
                    else
                    {
                        using var snapshot = new OdtSourceSnapshot(budget, context);
                        await snapshot.CaptureAsync(xml).ConfigureAwait(false);
                        if (snapshot.HasIdentities) { context.Unsupported("Repeated identities are retained only for the first expanded copy; references resolve to that copy."); }
                        for (long index = 0; index < repeat; index++)
                        {
                            await using var replay = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
                            if (!await replay.ReadAsync().ConfigureAwait(false)) { context.Invalid("The repeated row is empty."); }
                            await EmitRowAsync(replay, rowFormat, header, true, suppressIdentities || index != 0, null).ConfigureAwait(false);
                        }
                    }
                }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("This table block and its content have no preservation mapping and are omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a text table."); }
            }
        }
        if (!opened) { context.Unsupported("A table with no rows has no native table mapping and is omitted."); return; }
        if (merges.Any(m => m is not null && m.EndRow >= rowNumber)) { context.Invalid("A vertical merge extends beyond the table rows."); }
        if (borderRows is not null) { await borderRows.CompleteAsync().ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        Task EmitRowAsync(XmlPart source, WordTablePatch rowFormat, bool header, bool repeated, bool suppress, WordRevision? revision)
            => borderRows is null ? RowAsync(source, writer, rowFormat, header, repeated, suppress, revision, null)
                : borderRows.CaptureAsync((target, row) => RowAsync(source, target, rowFormat, header, repeated, suppress, revision, row));

        async Task RowAsync(XmlPart source, XmlWriter target, WordTablePatch rowFormat, bool header, bool repeated, bool suppress,
            WordRevision? revision, WordTableBorderRow? captured)
        {
            var rowCellStyle = styles.Explicit(DocumentTableFamily.Cell, source.Reader.GetAttribute("default-cell-style-name", Table), stylesDocument);
            source.CheckAttributes((Table, "style-name"), (Table, "default-cell-style-name"), (Table, "number-rows-repeated"));
            if (repeated && merges.Any(m => m is not null && m.EndRow >= rowNumber)) { context.Invalid("A row containing vertical merge continuations cannot be repeated."); }
            var rowHeight = rowFormat.RowHeight.Effective;
            if (rowHeight is { Twips: > 31680 } or { Twips: 0, Exact: true })
            { Limit("The table row height is outside the native Word range of 0 to 31680 twips, with a positive minimum for exact heights."); }
            await WordTableWriter.RowAsync(target, rowFormat.CannotSplit, rowHeight, header, revision).ConfigureAwait(false);
            var column = 0;
            var rowDepth = source.Reader.Depth;
            if (!source.Reader.IsEmptyElement)
            {
                while (await source.ReadAsync().ConfigureAwait(false))
                {
                    if (source.Reader.NodeType == XmlNodeType.EndElement && source.Reader.Depth == rowDepth) { break; }
                    if (source.Is(Table, "table-cell") || source.Is(Table, "covered-table-cell"))
                    {
                        var count = (int)Count(source, "number-columns-repeated", 63);
                        if (count > columns.Count - column) { context.Invalid("The row has more cells than its declared columns."); }
                        if (count == 1) { await CellAsync(source, false, suppress).ConfigureAwait(false); }
                        else
                        {
                            using var snapshot = new OdtSourceSnapshot(budget, context);
                            await snapshot.CaptureAsync(source).ConfigureAwait(false);
                            if (snapshot.HasIdentities) { context.Unsupported("Repeated identities are retained only for the first expanded copy; references resolve to that copy."); }
                            for (var index = 0; index < count; index++)
                            {
                                await using var replay = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
                                if (!await replay.ReadAsync().ConfigureAwait(false)) { context.Invalid("The repeated cell is empty."); }
                                await CellAsync(replay, true, suppress || index != 0).ConfigureAwait(false);
                            }
                        }
                    }
                    else if (source.Reader.NodeType == XmlNodeType.Element)
                    {
                        context.Unsupported("This row content has no preservation mapping and is omitted.");
                        await source.SkipElementAsync().ConfigureAwait(false);
                    }
                    else if (source.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A text table row requires cells."); }
                }
            }
            while (column < columns.Count)
            {
                if (Active(column) is not null) { context.Invalid("A required covered-cell placeholder is missing."); }
                var cell = CellFormat(column, null);
                await StartCellAsync(cell, 1, null, CellWidth(column, 1)).ConfigureAwait(false);
                await emptyCell(target, cell.Text, column == 0, false).ConfigureAwait(false);
                await target.WriteEndElementAsync().ConfigureAwait(false);
                column++;
            }
            await target.WriteEndElementAsync().ConfigureAwait(false);
            rowNumber++;

            async Task CellAsync(XmlPart cellXml, bool cellRepeated, bool repeatedIdentity)
            {
                var covered = cellXml.Is(Table, "covered-table-cell");
                if (covered)
                {
                    var merge = Active(column);
                    if (merge is null || merge.StartRow == rowNumber && merge.Column == column) { context.Invalid("A covered cell has no merge anchor."); }
                    if (repeated && merge.StartRow < rowNumber) { context.Invalid("A vertically merged row cannot be repeated."); }
                    if (cellXml.Reader.GetAttribute("style-name", Table) is not null) { context.Unsupported("Covered-cell styling has no separate native cell and is omitted."); }
                    CheckCellAttributes(cellXml, true);
                    await CoveredContentAsync(cellXml).ConfigureAwait(false);
                    if (merge.StartRow < rowNumber && merge.Column == column)
                    {
                        var continuation = merge.Format with { Top = new("nil", 0, null), Bottom = merge.EndRow == rowNumber ? merge.Format.Bottom : new("nil", 0, null) };
                        await StartCellAsync(continuation, merge.Width, "continue", CellWidth(column, merge.Width)).ConfigureAwait(false);
                        await emptyCell(target, WordStyleFormat.Empty, column == 0, true).ConfigureAwait(false);
                        await target.WriteEndElementAsync().ConfigureAwait(false);
                    }
                    column++;
                    return;
                }
                var span = (int)Count(cellXml, "number-columns-spanned", 63);
                var height = Count(cellXml, "number-rows-spanned", uint.MaxValue);
                if (span > columns.Count - column) { context.Invalid("A cell merge exceeds its table grid."); }
                if (cellRepeated && (span != 1 || height != 1)) { context.Invalid("Merged cells cannot use column repetition."); }
                if (repeated && height != 1) { context.Invalid("Rows containing vertical merges cannot be repeated."); }
                for (var index = column; index < column + span; index++) { if (Active(index) is not null) { context.Invalid("Table cell merges overlap or a covered placeholder is missing."); } }
                var cellFormat = CellFormat(column, cellXml.Reader.GetAttribute("style-name", Table));
                CheckCellAttributes(cellXml, false);
                if (cellFormat.DirectVerticalWriting && !(namedIndentGrid && format.Alignment == "left"
                    && columns.Count > 1 && format.LeftMargin is null or 0 && format.CollapsingBorders == true
                    && rowHeight is { Exact: true } && rowFormat.TextChangesOnly != false && headerDepth is null
                    && !repeated && !cellRepeated && span == 1 && height == 1 && cellFormat.Vertical is null or "top"))
                { cellFormat = cellFormat with { DirectVerticalWriting = false }; }
                if (span > 1 || height > 1)
                {
                    var range = new Merge(column, span, rowNumber, checked(rowNumber + height - 1), cellFormat);
                    for (var index = column; index < column + span; index++) { merges[index] = range; }
                }
                var painted = height > 1 ? cellFormat with { Bottom = new("nil", 0, null) } : cellFormat;
                var width = CellWidth(column, span);
                var widthBound = gridFits ? width ?? 0 : span == columns.Count && width is null ? tableWidth : 0;
                var supportsNamedIndents = namedIndentGrid && !header && !repeated && !cellRepeated && span == 1 && height == 1
                    && rowHeight is null && cellFormat.Vertical is null or "top";
                var horizontalInsets = Inset(cellFormat.PaddingLeft, cellFormat.Left ?? format.Left)
                    + Inset(cellFormat.PaddingRight, cellFormat.Right ?? format.Right);
                var tabGridAlignment = format.Alignment == "left"
                    || format.Alignment == "center" && columns.Count > 1 && format.Width <= namedIndentBodyWidth;
                var namedTabWidth = supportsNamedIndents && tabGridAlignment
                    && format.LeftMargin is null or 0 && width is > 0 && width <= namedIndentBodyWidth
                    ? width.Value - horizontalInsets : 0;
                var layout = new TableCellLayout(cellFormat.Vertical is "center" or "bottom", supportsNamedIndents, namedTabWidth,
                    widthBound - horizontalInsets,
                    height == 1 ? (rowHeight?.Twips ?? 0) - Inset(cellFormat.PaddingTop, cellFormat.Top ?? format.Top)
                        - Inset(cellFormat.PaddingBottom, cellFormat.Bottom ?? format.Bottom) : 0);
                await StartCellAsync(painted, span, height > 1 ? "restart" : null, width).ConfigureAwait(false);
                await cellContent(cellXml, target, cellFormat.Text, layout, repeatedIdentity, column == 0).ConfigureAwait(false);
                await target.WriteEndElementAsync().ConfigureAwait(false);
                column++;
            }

            WordTablePatch CellFormat(int position, string? own)
            {
                var patch = styles.CellFormat(styles.Explicit(DocumentTableFamily.Cell, own, stylesDocument), rowCellStyle, columns[position].CellStyle);
                if (patch.Fill is not (null or "auto"))
                {
                    HasCellShading = true;
                    return patch;
                }
                // Word may display no fill from table properties alone.
                var inheritedFill = rowFormat.Fill is null or "auto" ? format.Fill : rowFormat.Fill;
                if (inheritedFill is not (null or "auto")) { HasTableOrRowFillInCells = true; }
                else { inheritedFill = rowFormat.Fill ?? patch.Fill; }
                return inheritedFill == patch.Fill ? patch : patch with { Fill = inheritedFill };
            }

            Task StartCellAsync(WordTablePatch cellFormat, int span, string? merge, int? width)
            {
                if (rowHeightIncludesBorders.HasValue && !HasUnqualifiedRowHeightPolicy)
                {
                    var top = cellFormat.Top ?? (rowNumber == 0 ? format.Top : null);
                    if (rowHeightIncludesBorders == false && rowHeight is { } size)
                    {
                        HasUnqualifiedRowHeightPolicy = cellFormat.PaddingBottom is > 0
                            || !size.Exact && (cellFormat.PaddingTop is > 0 || top?.Visible == true);
                    }
                    if (precedingBorders is not null)
                    {
                        // Word's native row metrics can use the winning edge from the previous row.
                        var usesSharedEdge = rowHeight is { } height && (!height.Exact || format.CollapsingBorders != true);
                        var bottom = cellFormat.Bottom?.Visible == true ? cellFormat.Bottom : null;
                        for (var index = column; index < column + span; index++)
                        {
                            var preceding = precedingBorders[index];
                            precedingBorders[index] = bottom;
                            if (usesSharedEdge && preceding is not null
                                && (top?.Visible != true || preceding.Style != top.Style || preceding.Size > top.Size))
                            { HasUnqualifiedRowHeightPolicy = true; }
                        }
                    }
                }
                captured?.Cells.Add(new(column, cellFormat, span, merge, width));
                return WordTableWriter.CellAsync(target, cellFormat, span, merge, width);
            }
        }
    }

    private static long Inset(int? padding, WordBorder? border)
    {
        var size = border?.Size ?? 0;
        var stroke = border?.SourceComponents is { Absolute: true } widths
            ? Math.Max(widths.Twips, border.Style == "double" ? (size * 15L + 1) / 2 : 0)
            : (size * 5L + 1) / 2;
        return (padding ?? 0L) + stroke;
    }

    private Merge? Active(int column) => merges[column] is { } merge && merge.EndRow >= rowNumber ? merge : null;

    private int? CellWidth(int column, int span)
    {
        long total = 0;
        for (var index = column; index < column + span; index++) { if (widths[index] is not { } value) { return null; } else { total += value; } }
        if (total > int.MaxValue) { Limit("The cell width exceeds native Word units."); }
        return (int)total;
    }

    private IReadOnlyList<int?> Widths(WordTablePatch table)
    {
        var result = columns.Select(c => c.Format.Width).ToArray();
        var relative = columns.Where(c => c.Format.RelativeColumn is not null).ToArray();
        if (relative.Length == 0) { return result; }
        if (table.Width is not { } total)
        {
            context.Unsupported("Relative column weights without an absolute table width have no qualified grid mapping; absolute or automatic widths are used.");
            return result;
        }
        long fixedWidth = 0;
        foreach (var column in columns) { if (column.Format.RelativeColumn is null) { fixedWidth += column.Format.Width ?? 0; } }
        if (fixedWidth >= total) { context.Unsupported("The table width cannot fit its fixed columns; relative column weights are omitted."); return result; }
        var maximum = relative.Max(c => c.Format.RelativeColumn ?? 1);
        var sum = relative.Sum(c => (c.Format.RelativeColumn ?? 1) / maximum);
        for (var index = 0; index < columns.Count; index++)
        {
            if (columns[index].Format.RelativeColumn is { } weight)
            { result[index] = (int)decimal.Round((total - fixedWidth) * (weight / maximum) / sum, 0, MidpointRounding.AwayFromZero); }
        }
        return result;
    }

    private void CheckCellAttributes(XmlPart xml, bool covered)
    {
        var type = xml.Reader.GetAttribute("value-type", OdfPackage.Office);
        if (type is not (null or "string" or "void")) { context.Unsupported("Typed table-cell scalar behavior has no Word field mapping; paragraph text is retained and the scalar type is omitted."); }
        if (covered) { xml.CheckAttributes((Table, "style-name"), (Table, "number-columns-repeated"), (OdfPackage.Office, "value-type")); }
        else { xml.CheckAttributes((Table, "style-name"), (Table, "number-columns-repeated"), (Table, "number-columns-spanned"), (Table, "number-rows-spanned"), (OdfPackage.Office, "value-type")); }
    }

    private async Task CoveredContentAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        var warned = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return; }
            if (xml.Is(OdfPackage.Text, "p")) { xml.CheckAttributes(); }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                if (!warned) { context.Unsupported("Covered-cell content has no separate native cell and is omitted."); warned = true; }
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                {
                    if (!warned && xml.TextChunk(count).IndexOfAnyExcept(" \t\r\n") >= 0)
                    { context.Unsupported("Covered-cell text has no separate native cell and is omitted."); warned = true; }
                }
            }
        }
    }

    public static bool HasSingleExtent(XmlReader reader, string attribute)
        => reader.GetAttribute(attribute, OdfPackage.Table) is not { } value
            || uint.TryParse(value.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) && parsed == 1;

    private long Count(XmlPart xml, string name, ulong maximum)
    {
        var value = xml.Reader.GetAttribute(name, Table);
        if (value is null) { return 1; }
        var digits = value.AsSpan().Trim();
        if (digits.StartsWith("+", StringComparison.Ordinal)) { digits = digits[1..]; }
        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0 || digits.IndexOfAnyExcept('0') < 0) { context.Invalid("A text table repeat or span must be a positive integer."); }
        if (!ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > maximum) { Limit("A table repeat or span exceeds the native column or ZIP32 size bound."); }
        return (long)count;
    }

    private async Task EmptyTokenAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element || xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A table column declaration contains content."); }
        }
    }

    private void Limit(string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message);
    private sealed record Merge(int Column, int Width, long StartRow, long EndRow, WordTablePatch Format);
}
