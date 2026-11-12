using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsReader(OdfPackage package, XlsxWriter writer, SheetNames sheets,
    IMemoryBudget budget, ConversionContext context)
{
    private const string Office = OdfPackage.Office;
    private const string Table = OdfPackage.Table;
    private const string Text = OdfPackage.Text;
    private const int MaxRows = 1_048_576;
    private const int MaxColumns = 16_384;
    private const int MaxText = 32_767;

    public async Task ConvertAsync()
    {
        if (package.Contains("styles.xml"))
        {
            await using var styleStream = await package.OpenPartAsync("styles.xml").ConfigureAwait(false);
            await using var styles = new XmlPart(styleStream, budget, context);
            await ReadDocumentAsync(styles, true).ConfigureAwait(false);
        }
        await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        await ReadDocumentAsync(xml, false).ConfigureAwait(false);
    }

    private async Task ReadDocumentAsync(XmlPart xml, bool stylesOnly)
    {
        var rootSeen = false;
        var bodies = 0;
        var spreadsheets = 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && !rootSeen)
            {
                if (!xml.Is(Office, stylesOnly ? "document-styles" : "document-content")) { context.Invalid("The OpenDocument XML root is invalid."); }
                rootSeen = true;
                OdfPackage.CheckVersion(reader.GetAttribute("version", Office), context);
                xml.CheckAttributes((Office, "version"));
            }
            else if (!stylesOnly && xml.Is(Office, "body") && reader.Depth == 1)
            {
                if (++bodies != 1) { context.Invalid("The spreadsheet must have exactly one body."); }
                xml.CheckAttributes();
            }
            else if (!stylesOnly && xml.Is(Office, "spreadsheet") && reader.Depth == 2 && bodies == 1)
            {
                if (++spreadsheets != 1) { context.Invalid("The document must contain exactly one spreadsheet."); }
                await ReadSpreadsheetAsync(xml).ConfigureAwait(false);
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.NamespaceURI == Office
                && reader.LocalName is "styles" or "automatic-styles" or "master-styles" or "font-face-decls")
            {
                await ReadStyleContainerAsync(xml).ConfigureAwait(false);
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("An OpenDocument document feature is outside the supported profile.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside spreadsheet cells."); }
        }
        if (!rootSeen || !stylesOnly && (bodies != 1 || spreadsheets != 1 || sheets.Names.Count == 0))
        {
            context.Invalid("The input must contain a spreadsheet with at least one sheet.");
        }
    }

    private async Task ReadStyleContainerAsync(XmlPart xml)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("Source styles, fonts or page layouts are not yet supported.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a style container."); }
        }
    }

    private async Task ReadSpreadsheetAsync(XmlPart xml)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(Table, "table") && xml.Reader.Depth == depth + 1)
            {
                var name = xml.Reader.GetAttribute("name", Table);
                var index = sheets.Add(name);
                context.Sheet = name;
                xml.CheckAttributes((Table, "name"));
                await writer.WriteWorksheetAsync(index, output => ReadSheetAsync(xml, output)).ConfigureAwait(false);
                context.Sheet = null;
                context.Part = "content.xml";
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("A workbook feature is outside the supported profile.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside spreadsheet sheets."); }
        }
    }

    private async Task ReadSheetAsync(XmlPart xml, XmlWriter output)
    {
        context.Part = "content.xml";
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        var rowNumber = 1;
        var declaredColumns = 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(Table, "table-row") && xml.Reader.Depth == depth + 1)
            {
                var repeat = Repetitions(xml.Reader.GetAttribute("number-rows-repeated", Table), MaxRows);
                if (repeat > MaxRows - rowNumber + 1) { FormatLimit("The sheet exceeds the XLSX row bound."); }
                xml.CheckAttributes((Table, "number-rows-repeated"));
                using var row = new RowBuffer(budget, context);
                await ReadRowAsync(xml, row, rowNumber).ConfigureAwait(false);
                if (row.Cells.Count != 0)
                {
                    for (var index = 0; index < repeat; index++)
                    {
                        await writer.WriteRowAsync(output, row, rowNumber + index).ConfigureAwait(false);
                    }
                }
                rowNumber = checked(rowNumber + repeat);
            }
            else if (xml.Is(Table, "table-column") && xml.Reader.Depth == depth + 1)
            {
                var repeat = Repetitions(xml.Reader.GetAttribute("number-columns-repeated", Table), MaxColumns);
                if (repeat > MaxColumns - declaredColumns) { FormatLimit("The sheet exceeds the XLSX column bound."); }
                declaredColumns += repeat;
                xml.CheckAttributes((Table, "number-columns-repeated"));
                await RequireEmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("A sheet feature is outside the supported profile.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside spreadsheet rows."); }
        }
    }

    private async Task ReadRowAsync(XmlPart xml, RowBuffer row, int rowNumber)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        var column = 1;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { context.Cell = null; return; }
            if (xml.Reader.Depth == depth + 1 && (xml.Is(Table, "table-cell") || xml.Is(Table, "covered-table-cell")))
            {
                var repeat = Repetitions(xml.Reader.GetAttribute("number-columns-repeated", Table), MaxColumns);
                if (repeat > MaxColumns - column + 1) { FormatLimit("The row exceeds the XLSX column bound."); }
                context.Cell = XlsxWriter.Address(column, rowNumber);
                if (xml.Is(Table, "covered-table-cell"))
                {
                    context.Unsupported("Covered cells and merged ranges are not yet supported.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else { await ReadCellAsync(xml, row, column, repeat).ConfigureAwait(false); }
                column = checked(column + repeat);
                context.Cell = null;
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("A row feature is outside the supported profile.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside spreadsheet cells."); }
        }
    }

    private async Task ReadCellAsync(XmlPart xml, RowBuffer row, int column, int repeat)
    {
        var type = xml.Reader.GetAttribute("value-type", Office);
        if (type is not (null or "void" or "float" or "boolean" or "string"))
        {
            context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent,
                "This cell value type has no implemented preservation mapping.");
        }
        if (type != "float" && xml.Reader.GetAttribute("value", Office) is not null
            || type != "boolean" && xml.Reader.GetAttribute("boolean-value", Office) is not null
            || type != "string" && xml.Reader.GetAttribute("string-value", Office) is not null)
        {
            context.Invalid("A cell scalar attribute disagrees with its declared value type.");
        }
        var value = type switch
        {
            "float" => xml.Reader.GetAttribute("value", Office),
            "boolean" => xml.Reader.GetAttribute("boolean-value", Office),
            "string" => xml.Reader.GetAttribute("string-value", Office),
            _ => null
        };
        xml.CheckAttributes((Office, "value-type"), (Office, "value"), (Office, "boolean-value"),
            (Office, "string-value"), (Table, "number-columns-repeated"));
        var text = new StringBuilder();
        var paragraphs = 0;
        if (!xml.Reader.IsEmptyElement)
        {
            var depth = xml.Reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Text, "p") && xml.Reader.Depth == depth + 1)
                {
                    if (paragraphs++ != 0) { Append(text, "\n"); }
                    await ReadParagraphAsync(xml, text).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("A cell feature is outside the supported profile.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a cell paragraph."); }
            }
        }
        CellKind kind;
        switch (type)
        {
            case "float":
                if (value is null) { context.Invalid("The numeric cell has no scalar value."); }
                value = value.Trim();
                if (value is "INF" or "-INF" or "NaN") { FormatLimit("Non-finite numeric values cannot be represented in XLSX numeric cells."); }
                if (value.AsSpan().IndexOfAnyExcept("0123456789+-.eE") >= 0) { context.Invalid("The numeric cell has no valid XML numeric value."); }
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) { context.Invalid("The numeric cell has no valid scalar value."); }
                if (!double.IsFinite(number)) { FormatLimit("Non-finite numeric values cannot be represented in XLSX numeric cells."); }
                // Preserve the numeric lexical precision, without a double round trip.
                kind = CellKind.Number;
                row.Retain(value.Length);
                break;
            case "boolean":
                value = value?.Trim();
                if (value is not ("true" or "false" or "1" or "0")) { context.Invalid("The boolean cell has no valid scalar value."); }
                value = value is "true" or "1" ? "1" : "0";
                kind = CellKind.Boolean;
                row.Retain(value.Length);
                break;
            default:
                if (type is null or "void" && text.Length == 0) { return; }
                if (type == "void") { context.Invalid("A void cell cannot contain a text value."); }
                if (value is not null)
                {
                    if (value.Length > MaxText) { FormatLimit("The string exceeds the XLSX cell text bound."); }
                    if (paragraphs != 0 && !text.Equals(value.AsSpan()))
                    {
                        context.Unsupported("The string's display text differs from its scalar value; only the scalar value is preserved.");
                    }
                    row.Retain(value.Length);
                }
                else { value = row.RetainText(text); }
                kind = CellKind.String;
                break;
        }
        row.Add(new(column, repeat, kind, value));
    }

    private async Task ReadParagraphAsync(XmlPart xml, StringBuilder text)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return; }
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0) { Append(text, xml.TextChunk(count)); }
            }
            else if (xml.Is(Text, "s"))
            {
                var repeat = Repetitions(reader.GetAttribute("c", Text), MaxText);
                if (repeat > MaxText - text.Length) { FormatLimit("The string exceeds the XLSX cell text bound."); }
                xml.CheckAttributes((Text, "c"));
                text.Append(' ', repeat);
                await RequireEmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Is(Text, "tab") || xml.Is(Text, "line-break"))
            {
                Append(text, xml.Is(Text, "tab") ? "\t" : "\n");
                xml.CheckAttributes();
                await RequireEmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Is(Text, "span")) { xml.CheckAttributes(); }
            else if (xml.Is(Text, "a"))
            {
                context.Unsupported("Hyperlink targets are omitted; visible cell text is preserved.");
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("This text element is omitted from the cell.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task RequireEmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("This OpenDocument element must be empty."); }
        }
    }

    private int Repetitions(string? value, int maximum)
    {
        if (value is null) { return 1; }
        var digits = value.AsSpan().Trim();
        if (digits.StartsWith("+")) { digits = digits[1..]; }
        if (digits.Length == 0 || digits.IndexOfAnyExcept("0123456789") >= 0)
        {
            context.Invalid("A repeat count must be a positive integer.");
        }
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        {
            FormatLimit("A repeat count exceeds an XLSX format bound.");
        }
        if (count < 1) { context.Invalid("A repeat count must be positive."); }
        if (count > maximum) { FormatLimit("A repeat count exceeds an XLSX format bound."); }
        return count;
    }

    private void Append(StringBuilder builder, ReadOnlySpan<char> value)
    {
        if (value.Length > MaxText - builder.Length) { FormatLimit("The string exceeds the XLSX cell text bound."); }
        builder.Append(value);
    }

    private void FormatLimit(string message) => context.Fail(ConversionFailure.UnsupportedInput,
        ConversionDiagnosticCode.FormatLimit, message);
}
