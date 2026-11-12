using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class XlsxWriter(StreamingZipWriter archive, IMemoryBudget budget, ConversionContext context)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    public Task WriteWorksheetAsync(int index, Func<XmlWriter, Task> writeSheet)
        => WritePartAsync("xl/worksheets/sheet" + Invariant(index) + ".xml", async writer =>
        {
            await writer.WriteStartElementAsync(null, "worksheet", Main).ConfigureAwait(false);
            await writeSheet(writer).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        });

    public async Task StartRowsAsync(XmlWriter writer, IReadOnlyList<IndexRange> hiddenColumns)
    {
        if (hiddenColumns.Count != 0)
        {
            await writer.WriteStartElementAsync(null, "cols", Main).ConfigureAwait(false);
            foreach (var range in hiddenColumns)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "col", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "min", null, Invariant(range.First)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "max", null, Invariant(range.Last)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "hidden", null, "1").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteStartElementAsync(null, "sheetData", Main).ConfigureAwait(false);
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

    public async Task WriteRowAsync(XmlWriter writer, RowBuffer row, int number, bool hidden)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        await writer.WriteStartElementAsync(null, "row", Main).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, Invariant(number)).ConfigureAwait(false);
        if (hidden) { await writer.WriteAttributeStringAsync(null, "hidden", null, "1").ConfigureAwait(false); }
        foreach (var cell in row.Cells)
        {
            for (var repeat = 0; repeat < cell.Repeat; repeat++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var address = Address(cell.Column + repeat, number);
                context.Cell = address;
                await writer.WriteStartElementAsync(null, "c", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "t", null, cell.Kind switch
                {
                    CellKind.String => "inlineStr", CellKind.Boolean => "b", _ => "n"
                }).ConfigureAwait(false);
                if (cell.Kind == CellKind.String)
                {
                    await writer.WriteStartElementAsync(null, "is", Main).ConfigureAwait(false);
                    await writer.WriteStartElementAsync(null, "t", Main).ConfigureAwait(false);
                    await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
                    await WriteTextAsync(writer, cell.Value).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                else
                {
                    await writer.WriteElementStringAsync(null, "v", Main, cell.Value).ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        context.Cell = null;
    }

    public async Task FinishPartsAsync(SheetNames workbook)
    {
        var sheets = workbook.Names;
        context.Sheet = null;
        context.Cell = null;
        await WritePartAsync("xl/workbook.xml", async writer =>
        {
            await writer.WriteStartElementAsync(null, "workbook", Main).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "sheets", Main).ConfigureAwait(false);
            for (var index = 0; index < sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "sheet", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, EscapeName(sheets[index])).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "sheetId", null, Invariant(index + 1)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("r", "id", Relationships, "rId" + Invariant(index + 1)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            var definitionsStarted = false;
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
            if (definitionsStarted) { await writer.WriteEndElementAsync().ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WritePartAsync("xl/styles.xml", async writer =>
        {
            await writer.WriteStartElementAsync(null, "styleSheet", Main).ConfigureAwait(false);
            await writer.WriteRawAsync(
            "<fonts count=\"1\"><font><sz val=\"10\"/><name val=\"Arial\"/><family val=\"2\"/></font></fonts>"
            + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
            + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
            + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
            + "<cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs>"
            + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WritePartAsync("xl/_rels/workbook.xml.rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            for (var index = 1; index <= sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Relationship(writer, "rId" + Invariant(index), "worksheet", "worksheets/sheet" + Invariant(index) + ".xml").ConfigureAwait(false);
            }
            await Relationship(writer, "rIdStyles", "styles", "styles.xml").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        await WritePartAsync("_rels/.rels", async writer =>
        {
            await writer.WriteStartElementAsync(null, "Relationships", PackageRelationships).ConfigureAwait(false);
            await Relationship(writer, "rId1", "officeDocument", "xl/workbook.xml").ConfigureAwait(false);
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
            for (var index = 1; index <= sheets.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await Override("/xl/worksheets/sheet" + Invariant(index) + ".xml", "worksheet").ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);

            async Task Override(string part, string kind)
            {
                await writer.WriteStartElementAsync(null, "Override", types).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "PartName", null, part).ConfigureAwait(false);
                var mime = kind == "sheet" ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"
                    : "application/vnd.openxmlformats-officedocument.spreadsheetml." + kind + "+xml";
                await writer.WriteAttributeStringAsync(null, "ContentType", null, mime).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    private async Task WritePartAsync(string name, Func<XmlWriter, Task> write)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        context.Part = name;
        using var partMemory = context.Reserve(budget, 192 * 1024);
        await using var stream = await archive.OpenPartAsync(name).ConfigureAwait(false);
        await using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false, Indent = false,
            NewLineHandling = NewLineHandling.None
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

    private static async Task WriteTextAsync(XmlWriter writer, string value)
    {
        var start = 0;
        for (var index = 0; index < value.Length; index++)
        {
            var escape = value[index] == '_' && index + 6 < value.Length && value[index + 1] == 'x'
                && value[index + 6] == '_' && value.AsSpan(index + 2, 4).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
            if (value[index] != '\r' && !escape) { continue; }
            if (index > start) { await writer.WriteStringAsync(value[start..index]).ConfigureAwait(false); }
            await writer.WriteStringAsync(escape ? "_x005F_" : "_x000D_").ConfigureAwait(false);
            start = index + 1;
        }
        if (start == 0) { await writer.WriteStringAsync(value).ConfigureAwait(false); }
        else if (start < value.Length) { await writer.WriteStringAsync(value[start..]).ConfigureAwait(false); }
    }

    private static string EscapeName(string value)
    {
        var result = new StringBuilder();
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '_' && index + 6 < value.Length && value[index + 1] == 'x'
                && value[index + 6] == '_' && value.AsSpan(index + 2, 4).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0)
            {
                result.Append("_x005F_");
            }
            else { result.Append(value[index]); }
        }
        return result.ToString();
    }

    public static string Address(int column, int row)
    {
        Span<char> letters = stackalloc char[3];
        var position = FormatColumn(column, letters);
        return string.Concat(letters[position..], row.ToString(CultureInfo.InvariantCulture));
    }

    private static string ColumnName(int column)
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
}
