using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsReader(OdfPackage package, XlsxWriter writer, SheetNames sheets,
    SpreadsheetStyles styles, SpreadsheetSettings settings, SpreadsheetFormulas formulas, SpreadsheetValidations validations, SpreadsheetFilters filters, PackageImages images, bool calcProducer, IMemoryBudget budget, ConversionContext context)
{
    private const string Office = OdfPackage.Office;
    private const string Table = OdfPackage.Table;
    private const string Text = OdfPackage.Text;
    private const string CalcExtension = "urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0";
    private const int MaxRows = 1_048_576;
    private const int MaxColumns = 16_384;
    private const int MaxText = 32_767;
    private bool nativeErrors;
    private bool pageRightToLeft;
    private bool cellParagraphLayoutChecked;

    public async Task ConvertAsync()
    {
        if (package.Contains("styles.xml"))
        {
            await styles.ShapeUnderlines.CheckNamedStylesAsync(package).ConfigureAwait(false);
            await styles.NoteMarkers.CheckStylesAsync(package).ConfigureAwait(false);
            await using var styleStream = await package.OpenPartAsync("styles.xml").ConfigureAwait(false);
            await using var styleDocument = new XmlPart(styleStream, budget, context);
            await ReadDocumentAsync(styleDocument, true).ConfigureAwait(false);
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
        var scripts = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && !rootSeen)
            {
                if (!xml.Is(Office, stylesOnly ? "document-styles" : "document-content")) { context.Invalid("The OpenDocument XML root is invalid."); }
                rootSeen = true;
                var version = reader.GetAttribute("version", Office);
                OdfPackage.CheckVersion(version, context);
                if (!stylesOnly) { nativeErrors = version == "1.4"; }
                xml.CheckAttributes((Office, "version"));
            }
            else if (!stylesOnly && xml.Is(Office, "scripts") && reader.Depth == 1)
            {
                if (scripts || bodies != 0) { context.Invalid("One script registry may precede the document body."); }
                scripts = true;
                await OdfScripts.ReadAsync(xml, context).ConfigureAwait(false);
            }
            else if (!stylesOnly && xml.Is(Office, "body") && reader.Depth == 1)
            {
                if (++bodies != 1) { context.Invalid("The spreadsheet must have exactly one body."); }
                xml.CheckAttributes();
            }
            else if (!stylesOnly && xml.Is(Office, "spreadsheet") && reader.Depth == 2 && bodies == 1)
            {
                if (++spreadsheets != 1) { context.Invalid("The document must contain exactly one spreadsheet."); }
                // All automatic graphic declarations have been read. The effective flags now belong to their styles.
                styles.Decorations.Dispose();
                styles.Freeze(settings.GridColors);
                // Excel recomputes fixed row heights on opening a sheet without a view.
                if (styles.HasFixedRowHeights) { settings.RequireView(); }
                await ReadSpreadsheetAsync(xml).ConfigureAwait(false);
                styles.NoteMarkers.Dispose();
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.NamespaceURI == Office
                && reader.LocalName is "styles" or "automatic-styles" or "master-styles" or "font-face-decls")
            {
                await new OdsStyleReader(styles, filters.MayUseContentFontFaces, calcProducer, context).ReadContainerAsync(xml, stylesOnly).ConfigureAwait(false);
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

    private async Task ReadSpreadsheetAsync(XmlPart xml)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        var validationsSeen = false;
        var calculationsSeen = false;
        var namesSeen = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(Table, "table") && xml.Reader.Depth == depth + 1)
            {
                var name = xml.Reader.GetAttribute("name", Table);
                var index = sheets.Add(name);
                context.Sheet = name;
                context.Cell = null;
                var layout = styles.Layout(StyleFamily.Table, xml.Reader.GetAttribute("style-name", Table));
                if (layout.TableVisible == false) { sheets.Hide(index); }
                var print = styles.Printing.Resolve(layout.MasterPage, layout.PrintStart);
                pageRightToLeft = print?.Layout.RightToLeft ?? false;
                bool? rightToLeft = layout.Direction switch
                {
                    OdfWritingMode.LeftToRight => false, OdfWritingMode.RightToLeft => true,
                    OdfWritingMode.ContainingLayout => print?.Layout.RightToLeft ?? false, _ => null
                };
                var enabled = xml.Reader.GetAttribute("print", Table);
                if (enabled is not null)
                {
                    enabled = enabled.Trim(); if (enabled is not ("true" or "false" or "1" or "0")) { context.Invalid("A table print flag is invalid."); }
                    if (enabled is "false" or "0") { context.Unsupported("Excluding a visible worksheet from workbook printing has no native mapping; the sheet remains printable."); }
                }
                var singleColumn = SpreadsheetPrintAreas.Read(xml.Reader.GetAttribute("print-ranges", Table),
                    sheets.Names[index - 1], sheets, index, budget, context);
                if (singleColumn && (enabled is null or "true" or "1")
                    && print is { Layout: { FitTwoPages: true, Annotations: not true }, Orientation: "portrait", Paper: 1 }
                    && print.Stories?.ReservesHeader(print.Layout.Header) != true
                    && print.Stories?.ReservesFooter(print.Layout.Footer) != true)
                { print = print with { Layout = print.Layout with { FitWidth = 1, FitHeight = 2 } }; }
                var protection = SheetProtection.Read(xml, context);
                xml.CheckAttributes((Table, "name"), (Table, "style-name"), (Table, "print-ranges"), (Table, "print"),
                    (Table, "protected"), (Table, "protection-key"), (Table, "protection-key-digest-algorithm"),
                    (Table, "protection-key-digest-algorithm-2"), (SheetProtection.Extension, "protection-key-digest-algorithm-2"));
                using var bindings = new SheetValidations(validations, budget, context);
                using var geometry = new SheetGeometry(budget, context);
                var filter = filters.Match(sheets.Names[index - 1]);
                await writer.WriteWorksheetAsync(index, sheets.Names[index - 1], print, bindings, filter, geometry, rightToLeft, layout.TabColor,
                    (output, hyperlinks, pictures, comments) => ReadSheetAsync(xml, output, index, hyperlinks, pictures, comments, bindings, filter, protection, geometry, rightToLeft == true)).ConfigureAwait(false);
                context.Sheet = null;
                context.Part = "content.xml";
            }
            else if (xml.Is(Table, "named-expressions") && xml.Reader.Depth == depth + 1)
            {
                namesSeen = true;
                await formulas.ReadNamesAsync(xml, null).ConfigureAwait(false);
            }
            else if (xml.Is(Table, "calculation-settings") && xml.Reader.Depth == depth + 1)
            {
                if (calculationsSeen || validationsSeen || namesSeen || sheets.Names.Count != 0)
                { context.Invalid("One calculation-settings collection must precede formula definitions, validations and tables."); }
                calculationsSeen = true;
                await formulas.ReadCalculationSettingsAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Is(Table, "content-validations") && xml.Reader.Depth == depth + 1)
            {
                if (validationsSeen || sheets.Names.Count != 0) { context.Invalid("One content-validation collection must precede spreadsheet tables."); }
                validationsSeen = true;
                await validations.ReadAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Is(Table, "database-ranges") && xml.Reader.Depth == depth + 1)
            {
                // Already parsed and admitted by the planning pass before streaming sheets.
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("A workbook feature is outside the supported profile.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside spreadsheet sheets."); }
        }
    }

    private async Task ReadSheetAsync(XmlPart xml, XmlWriter output, int sheet, SheetHyperlinks hyperlinks, SheetDrawings pictures, SheetComments comments, SheetValidations bindings, SheetFilter? filter, SheetProtection protection, SheetGeometry geometry, bool rightToLeft)
    {
        context.Part = "content.xml";
        using var conditions = new SheetConditions(styles, geometry, budget, context);
        var viewport = settings.BeginViewport(sheet, !sheets.IsHidden(sheet), styles, rightToLeft);
        var depth = xml.Reader.Depth;
        var rowNumber = 1;
        var declaredColumns = 0;
        var rowsStarted = false;
        var rowGroups = 0;
        var columnGroups = 0;
        int? hiddenRowGroup = null;
        int? hiddenColumnGroup = null;
        int? headerRowDepth = null;
        int? headerColumnDepth = null;
        var headerRowStart = 0;
        var headerColumnStart = 0;
        var empty = xml.Reader.IsEmptyElement;
        while (!empty && await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.Depth == depth) { break; }
                if (reader.NamespaceURI == Table)
                {
                    if (reader.LocalName == "table-row-group")
                    {
                        rowGroups--;
                        if (reader.Depth == hiddenRowGroup) { hiddenRowGroup = null; }
                    }
                    else if (reader.LocalName == "table-column-group")
                    {
                        columnGroups--;
                        if (reader.Depth == hiddenColumnGroup) { hiddenColumnGroup = null; }
                    }
                }
                if (reader.Depth == headerRowDepth)
                {
                    if (rowNumber > headerRowStart) { sheets.SetPrintTitles(sheet, new(headerRowStart, rowNumber - 1), true); }
                    headerRowDepth = null;
                }
                if (reader.Depth == headerColumnDepth)
                {
                    if (declaredColumns >= headerColumnStart) { sheets.SetPrintTitles(sheet, new(headerColumnStart, declaredColumns), false); }
                    headerColumnDepth = null;
                }
            }
            else if (xml.Is(Table, "table-row"))
            {
                if (headerColumnDepth is not null || columnGroups != 0) { context.Invalid("A column container cannot contain rows."); }
                if (!rowsStarted)
                {
                    await StartRowsAsync().ConfigureAwait(false);
                    rowsStarted = true;
                }
                var repeat = Repetitions(reader.GetAttribute("number-rows-repeated", Table), MaxRows);
                if (repeat > MaxRows - rowNumber + 1) { FormatLimit("The sheet exceeds the XLSX row bound."); }
                var hidden = ReadVisibility(reader.GetAttribute("visibility", Table), filter?.CoversRows(rowNumber, repeat) == true)
                    || hiddenRowGroup is not null;
                var layoutName = reader.GetAttribute("style-name", Table);
                var layout = styles.Layout(StyleFamily.Row, layoutName);
                geometry.AddBreaks(rowNumber, repeat, layout, true);
                var defaultStyle = ReadDefaultStyle(xml);
                var format = new RowFormat(hidden, layoutName is null ? null : layout.Height, defaultStyle,
                    layoutName is null ? null : layout.Optimal, Math.Min(rowGroups, 7));
                viewport?.Rows(repeat, hidden, layout.Height);
                xml.CheckAttributes((Table, "number-rows-repeated"), (Table, "visibility"), (Table, "style-name"), (Table, "default-cell-style-name"));
                using var row = new RowBuffer(budget, context);
                await ReadRowAsync(xml, row, rowNumber, repeat, pictures, comments, sheets.Names[sheet - 1], bindings,
                    defaultStyle, geometry).ConfigureAwait(false);
                conditions.AddRow(row, rowNumber, repeat, defaultStyle);
                geometry.ValidateRow(row, rowNumber, repeat);
                filter?.Validate(row, rowNumber, repeat);
                hyperlinks.Add(row, rowNumber, repeat);
                if (writer.HasRowOutput(row, format, geometry))
                {
                    // Excel also needs the fixed default on rows that are written.
                    if (layoutName is null) { format = format with { Height = layout.FixedRowHeight }; }
                    await writer.WriteRowsAsync(output, row, rowNumber, repeat, format, geometry).ConfigureAwait(false);
                }
                rowNumber = checked(rowNumber + repeat);
            }
            else if (xml.Is(Table, "shapes"))
            {
                xml.CheckAttributes(); var shapesDepth = reader.Depth;
                if (!reader.IsEmptyElement)
                {
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == shapesDepth) { break; }
                        if (OdsDrawingReader.IsDrawingElement(reader) || xml.Is(OdsDrawingReader.Draw, "custom-shape"))
                        { await new OdsDrawingReader(package, sheets, images, styles, formulas.DateCalendarSupported, budget, context, pageRightToLeft ? OdfWritingMode.RightToLeft : OdfWritingMode.LeftToRight).ReadAsync(xml, pictures, sheets.Names[sheet - 1], 0, 0, 1, 1).ConfigureAwait(false); }
                        else if (reader.NodeType == XmlNodeType.Element)
                        { context.Unsupported(OdsDrawingReader.UnsupportedSheetShape); await xml.SkipElementAsync().ConfigureAwait(false); }
                        else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in worksheet shapes."); }
                    }
                }
            }
            else if (xml.Is(Table, "table-column"))
            {
                if (rowsStarted || headerRowDepth is not null || rowGroups != 0) { context.Invalid("Column declarations must precede rows."); }
                var repeat = Repetitions(reader.GetAttribute("number-columns-repeated", Table), MaxColumns);
                if (repeat > MaxColumns - declaredColumns) { FormatLimit("The sheet exceeds the XLSX column bound."); }
                var hidden = ReadVisibility(reader.GetAttribute("visibility", Table), false) || hiddenColumnGroup is not null;
                var (layout, width) = styles.ColumnLayout(reader.GetAttribute("style-name", Table));
                geometry.AddBreaks(declaredColumns + 1, repeat, layout, false);
                CheckColumnSizing(layout);
                var defaultStyle = ReadDefaultStyle(xml);
                conditions.AddColumn(declaredColumns + 1, repeat, defaultStyle);
                if (hidden || width is not null || defaultStyle is not null)
                {
                    geometry.AddColumns(new(declaredColumns + 1, declaredColumns + repeat, hidden, width, defaultStyle), styles.OwnFormat(defaultStyle) != 0);
                }
                declaredColumns += repeat;
                xml.CheckAttributes((Table, "number-columns-repeated"), (Table, "visibility"), (Table, "style-name"), (Table, "default-cell-style-name"));
                await RequireEmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Is(Table, "table-row-group"))
            {
                if (headerColumnDepth is not null || columnGroups != 0) { context.Invalid("A column container cannot contain row outlines."); }
                var collapsed = OdsTextTokens.IsCollapsedOutlineGroup(reader, context);
                xml.CheckAttributes((Table, "display"));
                context.Unsupported("Row outlines retain grouped cells, initial visibility and up to seven native levels. Separate group boundaries and collapse controls may differ.");
                if (!reader.IsEmptyElement)
                {
                    rowGroups++;
                    if (collapsed) { hiddenRowGroup ??= reader.Depth; }
                }
            }
            else if (xml.Is(Table, "table-column-group"))
            {
                if (rowsStarted || headerRowDepth is not null || rowGroups != 0) { context.Invalid("Column outlines must precede rows."); }
                var collapsed = OdsTextTokens.IsCollapsedOutlineGroup(reader, context);
                xml.CheckAttributes((Table, "display"));
                context.Unsupported("Column outline controls are omitted; column definitions and their initial visibility are retained.");
                if (!reader.IsEmptyElement)
                {
                    columnGroups++;
                    if (collapsed) { hiddenColumnGroup ??= reader.Depth; }
                }
            }
            else if (xml.Is(Table, "table-header-rows"))
            {
                if (headerRowDepth is not null || headerColumnDepth is not null) { context.Invalid("Header containers cannot be nested."); }
                xml.CheckAttributes();
                if (!reader.IsEmptyElement) { headerRowDepth = reader.Depth; headerRowStart = rowNumber; }
            }
            else if (xml.Is(Table, "table-header-columns"))
            {
                if (rowsStarted || headerRowDepth is not null || headerColumnDepth is not null) { context.Invalid("Column header declarations must precede rows and cannot be nested."); }
                xml.CheckAttributes();
                if (!reader.IsEmptyElement) { headerColumnDepth = reader.Depth; headerColumnStart = declaredColumns + 1; }
            }
            else if (xml.Is(Table, "table-rows") || xml.Is(Table, "table-columns")) { xml.CheckAttributes(); }
            else if (xml.Is(Table, "named-expressions") && reader.Depth == depth + 1)
            {
                await formulas.ReadNamesAsync(xml, sheet - 1).ConfigureAwait(false);
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1 && SheetProtection.IsPermissions(xml))
            {
                protection = await protection.ReadPermissionsAsync(xml, context).ConfigureAwait(false);
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("A sheet feature is outside the supported profile.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside spreadsheet rows."); }
        }
        geometry.Complete(rowNumber - 1);
        if (!rowsStarted) { await StartRowsAsync().ConfigureAwait(false); }
        if (viewport is not null) { settings.CompleteViewport(rowNumber - 1); }
        await output.WriteEndElementAsync().ConfigureAwait(false);
        await protection.WriteAsync(output).ConfigureAwait(false);
        if (filter is not null) { await filter.WriteAsync(output).ConfigureAwait(false); }
        await writer.WriteMergesAsync(output, geometry.Merges).ConfigureAwait(false);
        await conditions.WriteAsync(output).ConfigureAwait(false);

        async Task StartRowsAsync()
        {
            // Validate native widths before projecting their physical extent.
            await writer.StartRowsAsync(output, geometry.Columns).ConfigureAwait(false);
            viewport?.Columns(geometry.Columns, declaredColumns);
        }
    }

    private async Task ReadRowAsync(XmlPart xml, RowBuffer row, int rowNumber, int rowRepeat, SheetDrawings pictures, SheetComments comments,
        string sheet, SheetValidations bindings, CellStyleReference? rowStyle, SheetGeometry geometry)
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
                var covered = xml.Is(Table, "covered-table-cell");
                var columns = Repetitions(xml.Reader.GetAttribute("number-columns-spanned", Table), MaxColumns);
                var rows = Repetitions(xml.Reader.GetAttribute("number-rows-spanned", Table), MaxRows);
                if (covered && (xml.Reader.GetAttribute("number-columns-spanned", Table) is not null
                    || xml.Reader.GetAttribute("number-rows-spanned", Table) is not null))
                {
                    context.Invalid("A covered cell cannot itself span other cells.");
                }
                var sourceFormula = xml.Reader.GetAttribute("formula", Table);
                var matrixColumns = xml.Reader.GetAttribute("number-matrix-columns-spanned", Table);
                var matrixRows = xml.Reader.GetAttribute("number-matrix-rows-spanned", Table);
                MatrixExtent? matrix = null;
                if (matrixColumns is not null || matrixRows is not null)
                {
                    if (matrixColumns is null || matrixRows is null || sourceFormula is null)
                    { context.Invalid("An array anchor requires a formula and both matrix dimensions."); }
                    if (covered || columns != 1 || rows != 1)
                    { context.Invalid("An array anchor cannot be part of a merge."); }
                    matrix = new(Repetitions(matrixColumns, MaxColumns), Repetitions(matrixRows, MaxRows));
                }
                row.AddPlacement(new(column, repeat, columns, rows, covered, sourceFormula is not null, matrix));
                bindings.Add(xml.Reader.GetAttribute("content-validation-name", Table), column, repeat, rowNumber, rowRepeat);
                var formula = formulas.ReadCell(xml, sourceFormula, matrix);
                await ReadCellAsync(xml, row, column, repeat, rowNumber, rowRepeat, pictures, comments, sheet, formula,
                    calcProducer && sourceFormula is null && !covered, rowStyle, geometry).ConfigureAwait(false);
                column = checked(column + repeat);
                row.NextColumn = column;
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

    private async Task ReadCellAsync(XmlPart xml, RowBuffer row, int column, int repeat, int rowNumber, int rows,
        SheetDrawings pictures, SheetComments comments, string sheet, CellFormula? formula, bool calcLiteralCell,
        CellStyleReference? rowStyle, SheetGeometry geometry)
    {
        if (formula is { } compiled) { row.Retain(compiled.Expression.Length); }
        var type = xml.Reader.GetAttribute("value-type", Office);
        var extendedType = xml.Reader.GetAttribute("value-type", CalcExtension);
        var extendedError = extendedType == "error";
        var legacyError = extendedError && type == "string";
        var errorValue = type == "error" || extendedError;
        if (extendedType is not null && !extendedError && extendedType != type) { context.Unsupported("This extended cell value type has no preservation mapping."); }
        if (extendedError && type is not ("string" or "error")) { context.Invalid("An explicit error cache must use an error or ODF string representation."); }
        if (type == "error" && !nativeErrors)
        { context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent, "Native error scalars are supported only for ODF 1.4 content."); }
        if (type == "error" && (string.IsNullOrEmpty(xml.Reader.GetAttribute("string-value", Office)) || xml.Reader.GetAttribute("error", Office) is not null))
        { context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent, "Native error cells require a nonempty explicit string-value; display-only or prose error-attribute encodings have no qualified mapping."); }
        if (type is not (null or "void" or "float" or "boolean" or "string" or "error" or "date" or "time" or "percentage" or "currency"))
        {
            context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent,
                "This cell value type has no implemented preservation mapping.");
        }
        if (type is not ("float" or "percentage" or "currency") && xml.Reader.GetAttribute("value", Office) is not null
            || type != "boolean" && xml.Reader.GetAttribute("boolean-value", Office) is not null
            || type is not ("string" or "error") && xml.Reader.GetAttribute("string-value", Office) is not null
            || type != "date" && xml.Reader.GetAttribute("date-value", Office) is not null
            || type != "time" && xml.Reader.GetAttribute("time-value", Office) is not null
            || type != "currency" && xml.Reader.GetAttribute("currency", Office) is not null)
        {
            context.Invalid("A cell scalar attribute disagrees with its declared value type.");
        }
        var value = type switch
        {
            "float" or "percentage" or "currency" => xml.Reader.GetAttribute("value", Office),
            "boolean" => xml.Reader.GetAttribute("boolean-value", Office),
            "string" or "error" => xml.Reader.GetAttribute("string-value", Office),
            "date" => xml.Reader.GetAttribute("date-value", Office),
            "time" => xml.Reader.GetAttribute("time-value", Office),
            _ => null
        };
        const string invalidCurrency = "A currency cell requires a three-letter uppercase ISO currency code.";
        var currency = xml.Reader.GetAttribute("currency", Office);
        var legacyWon = type == "currency" && currency == SpreadsheetNumberFormats.LegacyKoreanWonSymbol;
        if (type == "currency" && !legacyWon && (currency is null || currency.Length != 3 || currency.AsSpan().IndexOfAnyExceptInRange('A', 'Z') >= 0))
        {
            context.Invalid(invalidCurrency);
        }
        if (currency is not null) { row.Retain(legacyWon ? 3 : currency.Length); }
        var styleName = xml.Reader.GetAttribute("style-name", Table);
        CellStyleReference? style = styleName is null ? null : styles.CellStyle(styleName);
        if (legacyWon)
        {
            // Calc can put the narrow won symbol in the currency identifier. The effective picture must identify it as Korean won.
            foreach (var span in geometry.StyleSpans(column, column + repeat - 1))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!styles.IsLegacyKoreanWonFormat(styles.CellFormat(style, rowStyle, span.Style))) { context.Invalid(invalidCurrency); }
            }
            currency = "KRW";
        }
        var directProtection = xml.Reader.GetAttribute("protected", Table);
        if (directProtection is not null)
        {
            if (!OdfLexical.TryBoolean(directProtection.AsSpan().Trim(" \t\r\n"), out var protectedCell))
            { context.Invalid("A direct cell protection flag is invalid."); }
            if (protectedCell)
            { context.Unsupported("Independent cell protection has no qualified XLSX mapping; sheet-conditional style protection is retained without the independent edit restriction."); }
        }
        xml.CheckAttributes((Office, "value-type"), (Office, "value"), (Office, "boolean-value"),
            (Office, "string-value"), (Office, "date-value"), (Office, "time-value"), (Office, "currency"), (Table, "number-columns-repeated"),
            (Table, "number-columns-spanned"), (Table, "number-rows-spanned"), (Table, "number-matrix-columns-spanned"), (Table, "number-matrix-rows-spanned"),
            (Table, "style-name"), (Table, "formula"), (Table, "content-validation-name"), (Table, "protected"), (CalcExtension, "value-type"));
        var text = new CellTextBuilder(row, context, MaxText);
        var keepRuns = true;
        var paragraphs = 0;
        var trackCalcSpaces = calcLiteralCell && type == "string" && value is null && !errorValue;
        var firstParagraphSpaces = 0;
        var firstParagraphTerminalSpace = false;
        var reportedBareSpaces = false;
        if (!xml.Reader.IsEmptyElement)
        {
            var depth = xml.Reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Text, "p") && xml.Reader.Depth == depth + 1)
                {
                    if (paragraphs++ != 0)
                    {
                        if (firstParagraphSpaces != 0)
                        {
                            PreserveCalcSpaces(firstParagraphSpaces);
                            firstParagraphSpaces = 0;
                        }
                        text.Append("\n");
                    }
                    var (bareSpaces, terminalSpace) = await ReadParagraphAsync(xml, text, row, comments, pictures, sheet, column,
                        rowNumber, repeat, rows, trackCalcSpaces).ConfigureAwait(false);
                    // The space-only case needs another paragraph. A terminal space needs a single paragraph.
                    if (paragraphs == 1)
                    {
                        firstParagraphSpaces = bareSpaces;
                        firstParagraphTerminalSpace = terminalSpace;
                    }
                    else if (bareSpaces != 0) { PreserveCalcSpaces(bareSpaces); }
                }
                else if (xml.Is(Office, "annotation") && xml.Reader.Depth == depth + 1)
                { await new OdsCommentReader(styles, budget, context).ReadAsync(xml, comments, column, rowNumber, repeat, rows).ConfigureAwait(false); }
                else if (OdsDrawingReader.IsDrawingElement(xml.Reader) && xml.Reader.Depth == depth + 1)
                { await new OdsDrawingReader(package, sheets, images, styles, formulas.DateCalendarSupported, budget, context, OdfWritingMode.LeftToRight).ReadAsync(xml, pictures, sheet, column, rowNumber, repeat, rows).ConfigureAwait(false); }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("A cell feature is outside the supported profile.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a cell paragraph."); }
            }
        }
        if (paragraphs == 1 && firstParagraphTerminalSpace)
        {
            context.Unsupported("ODF whitespace normalization removes this terminal ASCII space in a literal string cell. Lossy conversion retains the space for LibreOffice Calc compatibility.");
            text.Spaces(1);
        }
        CellKind kind;
        string? sourceValue = null;
        if ((type is not (null or "void" or "string") || errorValue) && text.HasFormatting)
        {
            context.Unsupported(errorValue ? "Rich formatting of an error display has no preservation mapping."
                : "Rich formatting of a numeric or boolean display string has no preservation mapping.");
        }
        if (formula is not null && !errorValue && text.HasFormatting && type is null or "string")
        {
            context.Unsupported("A formula string cache cannot retain rich text runs in XLSX.");
            keepRuns = false;
        }
        switch (type)
        {
            case "float":
            case "percentage":
            case "currency":
                if (value is null) { context.Invalid("The numeric cell has no scalar value."); }
                value = value.Trim();
                if (value is "INF" or "-INF" or "NaN") { FormatLimit("Non-finite numeric values cannot be represented in XLSX numeric cells."); }
                if (value.AsSpan().IndexOfAnyExcept("0123456789+-.eE") >= 0) { context.Invalid("The numeric cell has no valid XML numeric value."); }
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) { context.Invalid("The numeric cell has no valid scalar value."); }
                if (!double.IsFinite(number)) { FormatLimit("Non-finite numeric values cannot be represented in XLSX numeric cells."); }
                // Preserve the numeric lexical precision, without a double round trip.
                kind = type switch { "percentage" => CellKind.Percentage, "currency" => CellKind.Currency, _ => CellKind.Number };
                if (kind is CellKind.Percentage or CellKind.Currency) { sourceValue = value; }
                row.Retain(value.Length);
                break;
            case "date":
                (kind, value, sourceValue) = OdsTemporalValues.Date(value, formulas.Date1904, context);
                formulas.RecordCalendar(sourceValue);
                row.Retain(value.Length);
                row.Retain(sourceValue.Length);
                break;
            case "time":
                (value, sourceValue) = OdsTemporalValues.Duration(value, context);
                kind = CellKind.Time;
                row.Retain(value.Length);
                row.Retain(sourceValue.Length);
                break;
            case "boolean":
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var flag)) { context.Invalid("The boolean cell has no valid scalar value."); }
                value = flag ? "1" : "0";
                kind = CellKind.Boolean;
                row.Retain(value.Length);
                break;
            default:
                if (type is null or "void" && text.Length == 0)
                {
                    if (style is not null || formula is not null) { row.Add(new(column, repeat, CellKind.Blank, "", style, [], null, null, formula, null)); }
                    return;
                }
                if (type == "void") { context.Invalid("A void cell cannot contain a text value."); }
                // Calc writes an empty string-value and puts the error token in the cell paragraph.
                if (value is not null && !(legacyError && value.Length == 0))
                {
                    if (value.Length > MaxText) { FormatLimit("The string exceeds the XLSX cell text bound."); }
                    if (paragraphs != 0 && !text.EqualsValue(value))
                    {
                        if (errorValue || !MatchesNativeTextSection(value))
                        {
                            context.Unsupported(errorValue ? "The error display text differs from its scalar value; only the native error value is preserved."
                                : "The string's display text differs from its scalar value; only the scalar value is preserved.");
                        }
                        keepRuns = false;
                    }
                    row.Retain(value.Length);
                }
                else { value = text.RetainText(); }
                kind = CellKind.String;
                break;
        }
        if (errorValue)
        {
            if (legacyError)
            {
                // Calc-specific codes require a less specific native error. Use the native
                // convergence error for Err:523, consistent with recalculation in Excel.
                var mappedError = value switch
                {
                    "Err:502" or "Err:504" or "Err:508" or "Err:509" or "Err:510" or "Err:511" or "Err:522" => "#VALUE!",
                    "Err:518" => "#N/A",
                    "Err:523" => "#NUM!",
                    "#ADDIN?" or "#MACRO?" => "#NAME?",
                    _ => null
                };
                if (mappedError is not null)
                {
                    context.Unsupported($"The Calc error {value} loses its specific code when represented as {mappedError}.");
                    value = mappedError;
                }
            }
            if (!OpenFormula.IsError(value))
            {
                context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent, "This explicit source error value has no XLSX error mapping.");
            }
            kind = CellKind.Error;
        }
        row.Add(new(column, repeat, kind, value, style, kind == CellKind.String && keepRuns ? text.RetainRuns() : [], currency, sourceValue, formula, text.ResolveLink(kind, value)));

        bool MatchesNativeTextSection(string scalar)
        {
            if (!styles.Numbers.HasCompositeTextSections || !text.IsPlain) { return false; }
            for (var index = 0; index < repeat; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var styleId = styles.CellFormat(style, rowStyle, geometry.ColumnStyle(column + index));
                if (styles.TextAffixes(styleId) is not { } affixes || !text.EqualsFormattedValue(scalar, affixes)) { return false; }
            }
            return true;
        }

        void PreserveCalcSpaces(int count)
        {
            if (!reportedBareSpaces)
            {
                context.Unsupported("ODF whitespace normalization removes this bare space-only paragraph in a multiline literal string cell. Lossy conversion retains the spaces for LibreOffice Calc compatibility.");
                reportedBareSpaces = true;
            }
            text.Spaces(count);
        }
    }

    private async Task<(int BareSpaces, bool TerminalSpace)> ReadParagraphAsync(XmlPart xml, CellTextBuilder text, RowBuffer row, SheetComments comments,
        SheetDrawings pictures, string sheet, int column, int rowNumber, int columns, int rows, bool trackCalcSpaces)
    {
        text.BeginParagraph(trackCalcSpaces);
        var defaults = styles.Layout(StyleFamily.Paragraph, null);
        if (!cellParagraphLayoutChecked)
        {
            if (defaults.Direction is not null || defaults.AutomaticDirection == true || defaults.Horizontal is "start" or "end")
            { context.Unsupported("Paragraph direction on worksheet cell text has no qualified mapping; the cell's existing reading order is retained."); }
            if (defaults.HangingPunctuation is not null)
            { context.Unsupported("Hanging punctuation in worksheet cell text has no qualified mapping; the cell text is retained."); }
            if (defaults.TabStops is { Count: > 0 })
            { context.Unsupported("Explicit tab stops in worksheet cell text have no native mapping; the cell text is retained."); }
            defaults.Font.ReportShapeTypographyLoss(context, OdsTextTokens.CellStory);
            cellParagraphLayoutChecked = true;
        }
        var plainParagraph = !xml.Reader.HasAttributes;
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return default; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                var (bareSpaces, terminalSpace) = text.EndParagraph();
                return (bareSpaces, plainParagraph && terminalSpace);
            }
            if (reader.NodeType is not (XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
            { text.StopTrackingCalcSpaces(); }
            if (reader.NodeType == XmlNodeType.EndElement) { text.Exit(reader.Depth); }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0) { text.AppendCharacters(xml.TextChunk(count)); }
            }
            else if (xml.Is(Office, "annotation"))
            { await new OdsCommentReader(styles, budget, context).ReadAsync(xml, comments, column, rowNumber, columns, rows).ConfigureAwait(false); }
            else if (xml.Is(Office, "annotation-end"))
            { context.Unsupported("Annotation text ranges have no cell-note mapping; the note remains attached to its starting cell."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (OdsDrawingReader.IsDrawingElement(reader))
            { await new OdsDrawingReader(package, sheets, images, styles, formulas.DateCalendarSupported, budget, context, defaults.Direction is { } mode && mode != OdfWritingMode.ContainingLayout ? mode : OdfWritingMode.LeftToRight).ReadAsync(xml, pictures, sheet, column, rowNumber, columns, rows).ConfigureAwait(false); }
            else if (await OdsTextTokens.ReadAsync(xml, text, styles, context, shapeText: false).ConfigureAwait(false)) { }
            else if (xml.Is(Text, "a"))
            {
                const string xlink = "http://www.w3.org/1999/xlink";
                var target = SheetHyperlinks.Read(xml, row, context);
                var name = reader.GetAttribute("style-name", Text);
                var patch = name is null ? new FontPatch() : styles.TextPatch(name);
                var visited = reader.GetAttribute("visited-style-name", Text);
                if (visited is not null && styles.TextPatch(visited) != patch) { context.Unsupported("A different visited-link text style has no native mapping; the unvisited style is retained."); }
                xml.CheckAttributes((xlink, "href"), (xlink, "type"), (xlink, "actuate"),
                    (Office, "title"), (Text, "style-name"), (Text, "visited-style-name"));
                if (!reader.IsEmptyElement)
                { text.EnterLink(reader.Depth, patch.WithoutShapeTypography(context, OdsTextTokens.CellStory), target); }
                else if (target is not null) { context.Unsupported("An empty hyperlink anchor has no native clickable cell span; its target is omitted."); }
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("This text element is omitted from the cell.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
        }
        return default;
    }

    private Task RequireEmptyAsync(XmlPart xml) => OdsTextTokens.RequireEmptyAsync(xml, context);
    private int Repetitions(string? value, int maximum) => OdsTextTokens.Repetitions(value, maximum, context);

    private bool ReadVisibility(string? value, bool mappedFilter)
    {
        if (value is null or "visible") { return false; }
        if (value == "collapse") { return true; }
        if (value == "filter")
        {
            if (!mappedFilter) { context.Unsupported("Filter-hidden rows outside a mapped active AutoFilter are retained as manually hidden rows."); }
            return true;
        }
        context.Invalid("The row or column visibility is invalid.");
        return false;
    }

    private CellStyleReference? ReadDefaultStyle(XmlPart xml)
    {
        var name = xml.Reader.GetAttribute("default-cell-style-name", Table);
        return name is null ? null : styles.CellStyle(name);
    }

    private void CheckColumnSizing(StylePatch layout)
    {
        if (layout.Optimal == true) { context.Unsupported("Automatic column sizing is not implemented; only a supplied physical size can be preserved."); }
    }

    private void FormatLimit(string message) => context.Fail(ConversionFailure.UnsupportedInput,
        ConversionDiagnosticCode.FormatLimit, message);
}
