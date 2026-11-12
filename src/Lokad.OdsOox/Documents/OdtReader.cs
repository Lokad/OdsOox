using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtReader(OdfPackage package, TextStyles styles, TextNumbering numbering, DocumentTableStyles tables, DocumentGraphicStyles graphics, DocumentImages images, DocumentLinks links, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly OdtListReader lists = new(styles, numbering, tables, graphics, context);
    private readonly DocumentHeadings headings = new(numbering, budget, context);
    private readonly List<ImageFrame> pendingImages = [];
    private WordStyleFormat inherited = WordStyleFormat.Empty;
    private bool suppressIdentities;
    private bool lastBlockIsParagraph;
    public async Task ReadStylesAsync()
    {
        if (package.Contains("styles.xml")) { await ReadStylePartAsync("styles.xml", true).ConfigureAwait(false); }
        await ReadStylePartAsync("content.xml", false).ConfigureAwait(false);
        styles.Prepare();
        numbering.Prepare();
        tables.Prepare();
        graphics.Prepare();
        links.Prepare();
        if (styles.HasListReferences)
        {
            await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
            await using var xml = new XmlPart(stream, budget, context);
            await lists.ReadHintsAsync(xml).ConfigureAwait(false);
        }
    }

    private async Task ReadStylePartAsync(string part, bool document)
    {
        await using var stream = await package.OpenPartAsync(part).ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var root = false;
        var body = false;
        var containers = new HashSet<string>(StringComparer.Ordinal);
        var styleReader = new OdtStyleReader(styles, numbering, tables, graphics, context);
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && !root)
            {
                if (!xml.Is(OdfPackage.Office, document ? "document-styles" : "document-content")) { context.Invalid("The text document XML root is invalid."); }
                root = true;
                OdfPackage.CheckVersion(reader.GetAttribute("version", OdfPackage.Office), context);
                xml.CheckAttributes((OdfPackage.Office, "version"));
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1)
            {
                if (reader.NamespaceURI == OdfPackage.Office && reader.LocalName is "font-face-decls" or "automatic-styles" or "styles")
                {
                    if (!containers.Add(reader.LocalName)) { context.Invalid("A document style container is duplicated."); }
                    if (!document && reader.LocalName == "styles") { context.Invalid("Named document styles belong in styles.xml."); }
                    await styleReader.ReadContainerAsync(xml, document).ConfigureAwait(false);
                }
                else if (!document && xml.Is(OdfPackage.Office, "body"))
                {
                    if (body) { context.Invalid("The text document body is duplicated."); }
                    body = true;
                    await links.ReadBookmarksAsync(xml).ConfigureAwait(false);
                }
                else
                {
                    context.Unsupported("This document-level content or layout has no preservation mapping and is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside the document body."); }
        }
        if (!root || !document && !body) { context.Invalid("The text document root or body is missing."); }
    }

    public async Task WriteBodyAsync(XmlWriter writer)
    {
        await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var textSeen = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1)
            {
                if (!xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                xml.CheckAttributes();
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth == 2)
            {
                if (!xml.Is(OdfPackage.Office, "text")) { context.Invalid("The ODT body must contain a text document."); }
                if (textSeen) { context.Invalid("The ODT text body is duplicated."); }
                textSeen = true;
                xml.CheckAttributes();
                await WriteTextAsync(xml, writer).ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a document paragraph."); }
        }
        if (!textSeen) { context.Invalid("The ODT text body is missing."); }
        if (pendingImages.Count != 0)
        {
            await WriteImageCarrierAsync(writer).ConfigureAwait(false);
        }
    }

    private async Task WriteTextAsync(XmlPart xml, XmlWriter writer)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var body = xml.Is(OdfPackage.Office, "text");
        var blockSeen = false;
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(OdfPackage.Text, "p") || xml.Is(OdfPackage.Text, "h")) { blockSeen = true; await WriteParagraphAsync(xml, writer, null).ConfigureAwait(false); }
            else if (xml.Is(OdfPackage.Text, "list")) { blockSeen = true; await lists.WriteAsync(xml, writer, WriteParagraphAsync, WriteTableAsync, suppressIdentities).ConfigureAwait(false); }
            else if (xml.Is(OdfPackage.Table, "table")) { blockSeen = true; await WriteTableAsync(xml, writer).ConfigureAwait(false); }
            else if (xml.Is(OdtGraphicStyleReader.Draw, "frame"))
            {
                if (!body || blockSeen)
                {
                    context.Unsupported("A standalone page frame must precede body blocks in the implemented profile; the frame is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }
                var image = await ImageReader().ReadAsync(xml, styles.Default.Paragraph, true).ConfigureAwait(false);
                if (image is not null) { pendingImages.Add(image); }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("This document block and its content have no preservation mapping and are omitted.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Text document character data requires a paragraph."); }
        }
    }

    private async Task WriteTableAsync(XmlPart xml, XmlWriter writer)
    {
        // A first-page object must be anchored before a potentially paginated table.
        if (pendingImages.Count != 0) { await WriteImageCarrierAsync(writer).ConfigureAwait(false); }
        // Source tables can nest arbitrarily. Break synchronous continuation chains at
        // this structural boundary; memory admission, rather than a depth quota, governs it.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        await new OdtTableReader(tables, budget, context).WriteAsync(xml, writer, WriteCellAsync, EmptyParagraphAsync, suppressIdentities).ConfigureAwait(false);
        lastBlockIsParagraph = false;
    }

    private async Task WriteCellAsync(XmlPart xml, XmlWriter writer, WordStyleFormat cell, bool repeatedCopy)
    {
        var previous = inherited;
        var previousSuppression = suppressIdentities;
        var previousBlock = lastBlockIsParagraph;
        inherited = cell;
        suppressIdentities |= repeatedCopy;
        lastBlockIsParagraph = false;
        try
        {
            await WriteTextAsync(xml, writer).ConfigureAwait(false);
            if (!lastBlockIsParagraph) { await EmptyParagraphAsync(writer, cell).ConfigureAwait(false); }
        }
        finally
        {
            inherited = previous;
            suppressIdentities = previousSuppression;
            lastBlockIsParagraph = previousBlock;
        }
    }

    private async Task EmptyParagraphAsync(XmlWriter writer, WordStyleFormat cell)
    {
        await DocxWriter.Start(writer, "p").ConfigureAwait(false);
        await DocxWriter.WriteParagraphPropertiesAsync(writer, null, styles.Default.Paragraph.Overlay(cell.Paragraph), null,
            styles.Default.Run.Overlay(cell.Run)).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private async Task WriteParagraphAsync(XmlPart xml, XmlWriter writer, WordListParagraph? list)
    {
        var definition = styles.Find(true, xml.Reader.GetAttribute("style-name", OdfPackage.Text));
        var format = styles.ParagraphFormat(definition, inherited);
        if (xml.Is(OdfPackage.Text, "h"))
        {
            var heading = headings.Read(xml, format.ListStyle, list, new OdtListStyleReader(StyleReader(), numbering, context));
            list = heading.Numbering;
            format = format with { Paragraph = format.Paragraph with { OutlineLevel = heading.Level } };
            xml.CheckAttributes((OdfPackage.Text, "style-name"), (OdfPackage.Text, "outline-level"), (OdfPackage.Text, "restart-numbering"), (OdfPackage.Text, "start-value"), (OdfPackage.Text, "is-list-header"));
        }
        else
        {
            // A style's default outline level governs a future style-assignment action,
            // not the meaning of an existing text:p that happens to use that style.
            if (format.DefaultOutline is not null) { format = format with { Paragraph = format.Paragraph with { OutlineLevel = 9 } }; }
            xml.CheckAttributes((OdfPackage.Text, "style-name"));
        }
        if (list is not null)
        {
            // List alignment precedes paragraph defaults; explicit paragraph style properties
            // override the matching list properties independently (ODF 17.20).
            var explicitProperties = definition is null ? WordStyleFormat.Empty.Paragraph : styles.Format(definition).Paragraph;
            format = format with { Paragraph = format.Paragraph with
            {
                Left = explicitProperties.Left ?? (list.NumberingId is null ? list.Layout.Left : null),
                FirstLine = explicitProperties.FirstLine ?? (list.NumberingId is null ? 0 : null)
            } };
        }
        await DocxWriter.Start(writer, "p").ConfigureAwait(false);
        await DocxWriter.WriteParagraphPropertiesAsync(writer, definition?.Id, format.Paragraph, list,
            inherited == WordStyleFormat.Empty ? null : styles.Default.Run.Overlay(styles.ParagraphSourceFont(definition, inherited.Run))).ConfigureAwait(false);
        using var paragraph = new WordParagraph(writer, styles.ParagraphSourceFont(definition, inherited.Run), styles.Default.Run, styles.TextDefault, links, budget, context);
        await WritePendingImagesAsync(paragraph).ConfigureAwait(false);
        var depth = xml.Reader.Depth;
        int? anchorDepth = null;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var reader = xml.Reader;
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (reader.Depth == depth) { break; }
                    if (reader.Depth == anchorDepth) { await paragraph.EndLinkAsync().ConfigureAwait(false); anchorDepth = null; }
                    paragraph.Exit(reader.Depth);
                }
                else if (xml.Is(OdfPackage.Text, "span"))
                {
                    var style = styles.Find(false, reader.GetAttribute("style-name", OdfPackage.Text));
                    xml.CheckAttributes((OdfPackage.Text, "style-name"));
                    paragraph.Enter(reader.Depth, style is null ? WordStyleFormat.Empty.Run : styles.Format(style).Run, style?.Id);
                    if (reader.IsEmptyElement) { paragraph.Exit(reader.Depth); }
                }
                else if (xml.Is(OdfPackage.Text, "s"))
                {
                    var count = reader.GetAttribute("c", OdfPackage.Text);
                    var spaces = count is null ? 1L : SpaceCount(count);
                    xml.CheckAttributes((OdfPackage.Text, "c"));
                    await paragraph.SpacesAsync(spaces).ConfigureAwait(false);
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Text, "a") || xml.Is(OdtGraphicStyleReader.Draw, "a"))
                {
                    if (anchorDepth is not null) { context.Invalid("Nested source hyperlinks are not valid paragraph markup."); }
                    var hyperlink = links.ReadHyperlink(xml);
                    var style = styles.Find(false, reader.GetAttribute("style-name", OdfPackage.Text));
                    if (reader.GetAttribute("visited-style-name", OdfPackage.Text) is { } visited && visited != reader.GetAttribute("style-name", OdfPackage.Text))
                    { context.Unsupported("A separate visited-link style has no native run mapping; the ordinary link style is retained."); }
                    xml.CheckAttributes((DocumentLinks.Xlink, "href"), (DocumentLinks.Xlink, "type"), (DocumentLinks.Xlink, "actuate"), (DocumentLinks.Xlink, "show"),
                        (OdfPackage.Office, "title"), (OdfPackage.Office, "target-frame-name"), (OdfPackage.Text, "style-name"), (OdfPackage.Text, "visited-style-name"));
                    paragraph.EnterLink(reader.Depth, style is null ? WordStyleFormat.Empty.Run : styles.Format(style).Run, style?.Id, hyperlink);
                    anchorDepth = reader.Depth;
                    if (reader.IsEmptyElement) { await paragraph.EndLinkAsync().ConfigureAwait(false); paragraph.Exit(reader.Depth); anchorDepth = null; }
                }
                else if (xml.Is(OdfPackage.Text, "bookmark") || xml.Is(OdfPackage.Text, "bookmark-start") || xml.Is(OdfPackage.Text, "bookmark-end"))
                {
                    var bookmark = links.Bookmark(xml, suppressIdentities);
                    var token = reader.LocalName;
                    xml.CheckAttributes((OdfPackage.Text, "name"));
                    if (bookmark is not null)
                    {
                        if (token != "bookmark-end") { await paragraph.BookmarkAsync(bookmark, false).ConfigureAwait(false); }
                        if (token != "bookmark-start") { await paragraph.BookmarkAsync(bookmark, true).ConfigureAwait(false); }
                    }
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Text, "tab") || xml.Is(OdfPackage.Text, "line-break"))
                {
                    var token = reader.LocalName == "tab" ? "tab" : "br";
                    xml.CheckAttributes();
                    await paragraph.TokenAsync(token).ConfigureAwait(false);
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(OdtGraphicStyleReader.Draw, "frame"))
                {
                    var image = await ImageReader().ReadAsync(xml, format.Paragraph, false).ConfigureAwait(false);
                    if (image is not null) { await paragraph.DrawingAsync(image).ConfigureAwait(false); }
                }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("This inline document element and its content have no preservation mapping and are omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        await paragraph.CharactersAsync(new string(xml.TextChunk(count))).ConfigureAwait(false);
                    }
                }
            }
        }
        await paragraph.FinishAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        lastBlockIsParagraph = true;
    }

    private long SpaceCount(string value)
    {
        var digits = value.AsSpan().Trim();
        if (digits.StartsWith("+", StringComparison.Ordinal)) { digits = digits[1..]; }
        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0 || digits.IndexOfAnyExcept('0') < 0)
        {
            context.Invalid("The explicit space count must be a positive integer.");
        }
        if (!ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > uint.MaxValue)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                "The explicit spaces alone exceed the ZIP32 part size bound.");
        }
        return (long)count;
    }

    private OdtStyleReader StyleReader() => new(styles, numbering, tables, graphics, context);
    private OdtImageReader ImageReader() => new(images, graphics, StyleReader(), budget, context);
    private async Task WritePendingImagesAsync(WordParagraph paragraph)
    {
        foreach (var image in pendingImages) { await paragraph.DrawingAsync(image).ConfigureAwait(false); }
        pendingImages.Clear();
    }
    private async Task WriteImageCarrierAsync(XmlWriter writer)
    {
        await DocxWriter.Start(writer, "p").ConfigureAwait(false);
        await DocxWriter.Start(writer, "pPr").ConfigureAwait(false);
        await DocxWriter.Start(writer, "spacing").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "before", "0").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "after", "0").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "line", "1").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "lineRule", "exact").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        using var paragraph = new WordParagraph(writer, styles.Default.Run, styles.Default.Run, styles.TextDefault, links, budget, context);
        await WritePendingImagesAsync(paragraph).ConfigureAwait(false);
        await paragraph.FinishAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
    public void Dispose() { foreach (var image in pendingImages) { image.Dispose(); } headings.Dispose(); }
}
