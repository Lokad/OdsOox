using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtTableStyleReader(DocumentTableStyles styles, OdtStyleReader properties, ConversionContext context)
{
    private const string Style = OdtStyleReader.Style;
    private const string Fo = OdtStyleReader.Fo;
    public static DocumentTableFamily? Family(string? family) => family switch
    {
        "table" => DocumentTableFamily.Table, "table-row" => DocumentTableFamily.Row,
        "table-column" => DocumentTableFamily.Column, "table-cell" => DocumentTableFamily.Cell, _ => null
    };

    public async Task ReadAsync(XmlPart xml, DocumentTableFamily family, TextStyleScope scope, bool document)
    {
        var isDefault = xml.Is(Style, "default-style");
        var name = isDefault ? "" : xml.Reader.GetAttribute("name", Style);
        if (name is null) { context.Invalid("A document table style name is missing."); }
        if (name.Length == 0 && !isDefault) { context.Invalid("A document table style name is missing."); }
        var parent = xml.Reader.GetAttribute("parent-style-name", Style);
        var master = xml.Reader.GetAttribute("master-page-name", Style);
        if (master is not null && family != DocumentTableFamily.Table) { context.Unsupported("A master page on this table subfamily is omitted."); master = null; }
        if (isDefault) { xml.CheckAttributes((Style, "family")); }
        else { xml.CheckAttributes((Style, "name"), (Style, "family"), (Style, "parent-style-name"), (Style, "display-name"), (Style, "master-page-name")); }
        var patch = new WordTablePatch();
        TextFontAliases aliases = default;
        var depth = xml.Reader.Depth;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    var group = xml.Reader.LocalName;
                    if (!seen.Add(group)) { context.Invalid("A document table style property group is duplicated."); }
                    if (family == DocumentTableFamily.Cell && xml.Is(Style, "text-properties"))
                    {
                        var (font, fontAliases, _) = properties.ReadText(xml, document, scope == TextStyleScope.Named && !isDefault,
                            false, defaultGraphic: false, defaultParagraph: false);
                        aliases = fontAliases;
                        patch = patch with { Text = patch.Text with { Run = font } };
                    }
                    else if (family == DocumentTableFamily.Cell && xml.Is(Style, "paragraph-properties"))
                    {
                        var paragraph = await properties.ReadParagraphAsync(xml,
                            isDefault ? ParagraphPropertyScope.DefaultCell : ParagraphPropertyScope.Style).ConfigureAwait(false);
                        patch = patch with { Text = patch.Text with { Paragraph = paragraph.Format } };
                        continue;
                    }
                    else if (xml.Reader.NamespaceURI == Style && group == (family switch
                    {
                        DocumentTableFamily.Table => "table-properties", DocumentTableFamily.Row => "table-row-properties",
                        DocumentTableFamily.Column => "table-column-properties", _ => "table-cell-properties"
                    }))
                    {
                        var directContentStyle = scope == TextStyleScope.ContentAutomatic && !isDefault && parent is null;
                        patch = patch.Overlay(ReadProperties(xml, family, directContentStyle));
                    }
                    else
                    {
                        context.Unsupported("This document table property group has no preservation mapping and is omitted.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a document table style."); }
            }
        }
        patch = patch with { Text = patch.Text with { MasterPage = master } };
        styles.Add(new(family, scope, name), parent, patch, aliases, document, isDefault);
    }

    private WordTablePatch ReadProperties(XmlPart xml, DocumentTableFamily family, bool directContentStyle)
    {
        var patch = new WordTablePatch();
        WordBorder? all = null;
        OdtDoubleBorderWidths? allWidths = null, leftWidths = null, rightWidths = null, topWidths = null, bottomWidths = null;
        int? padding = null;
        int? exactHeight = null;
        int? minimumHeight = null;
        bool? optimal = null;
        var alignMargins = false;
        var before = false;
        var after = false;
        if (!xml.Reader.MoveToFirstAttribute()) { return patch; }
        do
        {
            var reader = xml.Reader;
            var ns = reader.NamespaceURI;
            var name = reader.LocalName;
            var value = reader.Value;
            if (ns == "http://www.w3.org/2000/xmlns/") { continue; }
            if (ns == Style && name == "width" && family == DocumentTableFamily.Table || ns == Style && name == "column-width" && family == DocumentTableFamily.Column)
            {
                patch = patch with { Width = properties.Length(value, 20, false) };
            }
            else if (family == DocumentTableFamily.Table && (ns == Fo && name is "break-before" or "break-after" || ns == Style && name == "page-number"))
            {
                before |= name == "break-before"; after |= name == "break-after";
                patch = patch with { Text = patch.Text with { Paragraph = properties.Flow(patch.Text.Paragraph, name, value) } };
            }
            else if (ns == Style && name == "rel-width" && family == DocumentTableFamily.Table)
            {
                if (!value.EndsWith('%')) { context.Invalid("The relative table width is invalid."); }
                if (!decimal.TryParse(value.AsSpan(0, value.Length - 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent) || percent < 0)
                { context.Invalid("The relative table width is invalid."); }
                if (percent == 0 || percent > 100) { context.Unsupported("Relative table width outside the qualified positive 100% range is replaced by full width."); percent = 100; }
                patch = patch with { PercentWidth = (int)decimal.Round(percent * 50, 0, MidpointRounding.AwayFromZero) };
            }
            else if (ns == Style && name == "rel-column-width" && family == DocumentTableFamily.Column)
            {
                if (!value.EndsWith('*')) { context.Invalid("The relative column width is invalid."); }
                if (!decimal.TryParse(value.AsSpan(0, value.Length - 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var weight) || weight <= 0)
                { context.Invalid("The relative column width is invalid."); }
                patch = patch with { RelativeColumn = weight };
            }
            else if (ns == OdfPackage.Table && name == "border-model" && family == DocumentTableFamily.Table)
            {
                var model = value.AsSpan().Trim(" \t\r\n");
                if (model is not ("collapsing" or "separating")) { context.Invalid("The table border model is invalid."); }
                patch = patch with { CollapsingBorders = model is "collapsing" };
                if (model is "separating") { context.Unsupported("Separate cell borders have no qualified native zero-gap mapping; native collapsed borders are retained."); }
            }
            else if (ns == OdfPackage.Table && name == "align" && family == DocumentTableFamily.Table)
            {
                if (value is "left" or "right" or "center") { patch = patch with { Alignment = value }; }
                else if (value == "margins") { patch = patch with { Alignment = "left" }; alignMargins = true; }
                else { Unsupported(); }
            }
            else if (ns == Fo && name == "margin-left" && family == DocumentTableFamily.Table) { patch = patch with { LeftMargin = properties.Length(value, 20, true) }; }
            else if (ns == Fo && family == DocumentTableFamily.Table && name is "margin-top" or "margin-right" or "margin-bottom")
            {
                if (properties.Length(value, 20, true) != 0) { Unsupported(); }
            }
            else if (ns == Style && family == DocumentTableFamily.Row && name is "row-height" or "min-row-height")
            {
                var length = properties.Length(value, 20, false);
                if (name == "row-height")
                {
                    if (length == 0 && value.AsSpan(..^2).IndexOfAnyInRange('1', '9') < 0)
                    { context.Invalid("A fixed table row height must be positive."); }
                    exactHeight = length;
                }
                else { minimumHeight = length; }
            }
            else if (ns == Fo && name == "keep-together" && family == DocumentTableFamily.Row)
            {
                if (value is "auto" or "always") { patch = patch with { CannotSplit = value == "always" }; }
                else { Unsupported(); }
            }
            else if (ns == OdfPackage.LibreOfficeExtension && name == "text-changes-only" && family == DocumentTableFamily.Row)
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var textOnly))
                { context.Invalid("The tracked table row text-only flag is invalid."); }
                patch = patch with { TextChangesOnly = textOnly };
            }
            else if (ns == Style && name == "use-optimal-row-height" && family == DocumentTableFamily.Row)
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var automatic))
                { context.Invalid("The optimal row height flag is invalid."); }
                optimal = automatic;
            }
            else if (ns == Fo && name == "background-color" && family is DocumentTableFamily.Table or DocumentTableFamily.Cell or DocumentTableFamily.Row)
            { patch = patch with { Fill = value == "transparent" ? "auto" : Color(value) }; }
            else if (ns == Fo && family is DocumentTableFamily.Table or DocumentTableFamily.Cell && name is "border" or "border-left" or "border-right" or "border-top" or "border-bottom")
            {
                var border = properties.ReadBorder(value, "document table", family == DocumentTableFamily.Cell);
                switch (name)
                {
                    case "border": all = border; break;
                    case "border-left": patch = patch with { Left = border }; break;
                    case "border-right": patch = patch with { Right = border }; break;
                    case "border-top": patch = patch with { Top = border }; break;
                    case "border-bottom": patch = patch with { Bottom = border }; break;
                    default: Unsupported(); break;
                }
            }
            else if (ns == Style && family == DocumentTableFamily.Cell && name is "border-line-width" or "border-line-width-left"
                or "border-line-width-right" or "border-line-width-top" or "border-line-width-bottom")
            {
                var widths = OdtDoubleBorderWidths.Read(value, context);
                switch (name)
                {
                    case "border-line-width-left": leftWidths = widths; break;
                    case "border-line-width-right": rightWidths = widths; break;
                    case "border-line-width-top": topWidths = widths; break;
                    case "border-line-width-bottom": bottomWidths = widths; break;
                    default: allWidths = widths; break;
                }
            }
            else if (ns == Fo && family == DocumentTableFamily.Cell && name is "padding" or "padding-left" or "padding-right" or "padding-top" or "padding-bottom")
            {
                var length = properties.Length(value, 20, false);
                switch (name)
                {
                    case "padding": padding = length; break;
                    case "padding-left": patch = patch with { PaddingLeft = length }; break;
                    case "padding-right": patch = patch with { PaddingRight = length }; break;
                    case "padding-top": patch = patch with { PaddingTop = length }; break;
                    case "padding-bottom": patch = patch with { PaddingBottom = length }; break;
                    default: Unsupported(); break;
                }
            }
            else if (ns == Style && name == "writing-mode" && family == DocumentTableFamily.Cell
                && value == "tb-rl" && directContentStyle)
            {
                context.Unsupported("Vertical table-cell writing mode tb-rl has no exact native line and row geometry. "
                    + "Lossy conversion uses editable vertical text in eligible fixed body cells and omits the direction elsewhere.");
                patch = patch with { DirectVerticalWriting = true };
            }
            else if (ns == Style && name == "vertical-align" && family == DocumentTableFamily.Cell)
            {
                if (value is "top" or "middle" or "bottom") { patch = patch with { Vertical = value == "middle" ? "center" : value }; }
                else { Unsupported(); }
            }
            else { Unsupported(); }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
        if (before && after) { context.Invalid("A table property group cannot specify both break-before and break-after."); }
        if (alignMargins && patch.PercentWidth is null) { patch = patch with { PercentWidth = 5000 }; }
        if (family == DocumentTableFamily.Row)
        {
            // Keep the declared fixed/minimum choice until style inheritance and the
            // independently inherited optimal flag have both been resolved.
            patch = patch with { RowHeight = new(exactHeight ?? minimumHeight, exactHeight is not null, minimumHeight, optimal) };
        }
        return patch with
        {
            Left = patch.Left ?? all, Right = patch.Right ?? all, Top = patch.Top ?? all, Bottom = patch.Bottom ?? all,
            CellBorderWidths = allWidths is null && leftWidths is null && rightWidths is null && topWidths is null && bottomWidths is null
                ? null : new(leftWidths ?? allWidths, rightWidths ?? allWidths, topWidths ?? allWidths, bottomWidths ?? allWidths),
            PaddingLeft = patch.PaddingLeft ?? padding, PaddingRight = patch.PaddingRight ?? padding,
            PaddingTop = patch.PaddingTop ?? padding, PaddingBottom = patch.PaddingBottom ?? padding
        };
        void Unsupported() => context.Unsupported("This document table property has no preservation mapping and is omitted.");
    }

    private string Color(string value)
    {
        if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid("A document table color is invalid."); }
        return rgb;
    }

}
