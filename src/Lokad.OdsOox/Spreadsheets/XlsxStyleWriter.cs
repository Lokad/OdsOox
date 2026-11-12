using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class XlsxStyleWriter(SpreadsheetStyles styles, ConversionContext context)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public async Task WriteAsync(XmlWriter writer)
    {
        await writer.WriteStartElementAsync(null, "styleSheet", Main).ConfigureAwait(false);
        if (styles.Numbers.Codes.Count != 0)
        {
            await StartTable("numFmts", styles.Numbers.Codes.Count).ConfigureAwait(false);
            for (var index = 0; index < styles.Numbers.Codes.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "numFmt", Main).ConfigureAwait(false);
                await Attribute(writer, "numFmtId", Invariant(index + 164)).ConfigureAwait(false);
                await Attribute(writer, "formatCode", XlsxWriter.EscapeName(styles.Numbers.Codes[index])).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await StartTable("fonts", styles.Fonts.Count).ConfigureAwait(false);
        foreach (var font in styles.Fonts)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "font", Main).ConfigureAwait(false);
            await WriteFontAsync(writer, font, false).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await StartTable("fills", styles.Fills.Count).ConfigureAwait(false);
        foreach (var fill in styles.Fills)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "fill", Main).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "patternFill", Main).ConfigureAwait(false);
            await Attribute(writer, "patternType", fill is "none" or "gray125" ? fill : "solid").ConfigureAwait(false);
            if (fill is not ("none" or "gray125"))
            {
                await Color(writer, "fgColor", fill).ConfigureAwait(false);
                await writer.WriteStartElementAsync(null, "bgColor", Main).ConfigureAwait(false);
                await Attribute(writer, "indexed", "64").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await StartTable("borders", styles.Borders.Count).ConfigureAwait(false);
        foreach (var border in styles.Borders)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "border", Main).ConfigureAwait(false);
            await Side("left", border.Left).ConfigureAwait(false);
            await Side("right", border.Right).ConfigureAwait(false);
            await Side("top", border.Top).ConfigureAwait(false);
            await Side("bottom", border.Bottom).ConfigureAwait(false);
            await writer.WriteElementStringAsync(null, "diagonal", Main, "").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await StartTable("cellStyleXfs", styles.NamedStyles.Count).ConfigureAwait(false);
        foreach (var style in styles.NamedStyles)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await Format(styles.Formats[style.Format], false).ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await StartTable("cellXfs", styles.Formats.Count).ConfigureAwait(false);
        foreach (var format in styles.Formats)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await Format(format, true).ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await StartTable("cellStyles", styles.NamedStyles.Count).ConfigureAwait(false);
        for (var index = 0; index < styles.NamedStyles.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "cellStyle", Main).ConfigureAwait(false);
            await Attribute(writer, "name", XlsxWriter.EscapeName(styles.NamedStyles[index].Name)).ConfigureAwait(false);
            await Attribute(writer, "xfId", Invariant(index)).ConfigureAwait(false);
            if (index == 0) { await Attribute(writer, "builtinId", "0").ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        async Task StartTable(string name, int count)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            await Attribute(writer, "count", Invariant(count)).ConfigureAwait(false);
        }

        async Task Side(string name, BorderSide side)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            if (side.Style != "none") { await Attribute(writer, "style", side.Style).ConfigureAwait(false); }
            if (side.Color is { } color) { await Color(writer, "color", color).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }

        async Task Format(CellFormat format, bool cell)
        {
            await writer.WriteStartElementAsync(null, "xf", Main).ConfigureAwait(false);
            await Attribute(writer, "numFmtId", Invariant(format.NumberFormat?.Id ?? 0)).ConfigureAwait(false);
            await Attribute(writer, "fontId", Invariant(format.Font)).ConfigureAwait(false);
            await Attribute(writer, "fillId", Invariant(format.Fill)).ConfigureAwait(false);
            await Attribute(writer, "borderId", Invariant(format.Border)).ConfigureAwait(false);
            if (cell)
            {
                await Attribute(writer, "xfId", Invariant(format.BaseStyle)).ConfigureAwait(false);
                await Attribute(writer, "applyFont", "1").ConfigureAwait(false);
                await Attribute(writer, "applyFill", "1").ConfigureAwait(false);
                await Attribute(writer, "applyBorder", "1").ConfigureAwait(false);
                await Attribute(writer, "applyAlignment", "1").ConfigureAwait(false);
                await Attribute(writer, "applyNumberFormat", "1").ConfigureAwait(false);
            }
            var alignment = format.Alignment;
            await writer.WriteStartElementAsync(null, "alignment", Main).ConfigureAwait(false);
            await Attribute(writer, "horizontal", alignment.Horizontal).ConfigureAwait(false);
            await Attribute(writer, "vertical", alignment.Vertical).ConfigureAwait(false);
            await Attribute(writer, "wrapText", alignment.Wrap ? "1" : "0").ConfigureAwait(false);
            await Attribute(writer, "shrinkToFit", alignment.Shrink ? "1" : "0").ConfigureAwait(false);
            await Attribute(writer, "textRotation", Invariant(alignment.Rotation)).ConfigureAwait(false);
            await Attribute(writer, "indent", Invariant(alignment.Indent)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    public static async Task WriteFontAsync(XmlWriter writer, FontSpec font, bool run)
    {
        await Value("b", font.Bold ? "1" : "0").ConfigureAwait(false);
        await Value("i", font.Italic ? "1" : "0").ConfigureAwait(false);
        await Value("strike", font.Strike ? "1" : "0").ConfigureAwait(false);
        await Value("u", font.Underline).ConfigureAwait(false);
        await Value("sz", font.Size.ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false);
        if (font.Color is { } color) { await Color(writer, "color", color).ConfigureAwait(false); }
        await Value(run ? "rFont" : "name", XlsxWriter.EscapeName(font.Name)).ConfigureAwait(false);

        async Task Value(string name, string value)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            await Attribute(writer, "val", value).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    private static async Task Color(XmlWriter writer, string element, string value)
    {
        await writer.WriteStartElementAsync(null, element, Main).ConfigureAwait(false);
        await Attribute(writer, "rgb", value).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
    private static Task Attribute(XmlWriter writer, string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
