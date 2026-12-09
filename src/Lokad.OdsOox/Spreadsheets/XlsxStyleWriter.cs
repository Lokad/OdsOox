using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class XlsxStyleWriter(SpreadsheetStyles styles, ConversionContext context)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string ExtendedNumberFormat = "http://schemas.microsoft.com/office/spreadsheetml/2015/02/main";
    public async Task WriteAsync(XmlWriter writer)
    {
        await writer.WriteStartElementAsync(null, "styleSheet", Main).ConfigureAwait(false);
        var pictures = styles.Numbers.Pictures;
        if (pictures.Any(picture => picture.ExtendedCode is not null))
        {
            await writer.WriteAttributeStringAsync("xmlns", "x16r2", null, ExtendedNumberFormat).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("mc", "Ignorable", MarkupCompatibility, "x16r2").ConfigureAwait(false);
        }
        if (pictures.Count != 0)
        {
            await StartTable("numFmts", pictures.Count).ConfigureAwait(false);
            for (var index = 0; index < pictures.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await NumberFormat(index + 164, pictures[index]).ConfigureAwait(false);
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
        // A qualified indexed bottom has one complete border shape per palette color.
        // Appending native variants leaves all earlier literal border IDs intact.
        var indexedBorders = new Dictionary<(int Border, int Index), int>();
        foreach (var format in styles.Formats)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (format.IndexedBottom is { } index)
            { indexedBorders.TryAdd((format.Border, index), styles.Borders.Count + indexedBorders.Count); }
        }
        await StartTable("borders", styles.Borders.Count + indexedBorders.Count).ConfigureAwait(false);
        foreach (var border in styles.Borders) { await Border(border, null).ConfigureAwait(false); }
        foreach (var (border, index) in indexedBorders.Keys)
        { await Border(styles.Borders[border], index).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await StartTable("cellStyleXfs", styles.NamedStyles.Count).ConfigureAwait(false);
        foreach (var style in styles.NamedStyles)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await Format(styles.Formats[styles.NativeFormat(style.Format)], false).ConfigureAwait(false);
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
        if (styles.Conditions.Formats.Count != 0)
        {
            await StartTable("dxfs", styles.Conditions.Formats.Count).ConfigureAwait(false);
            foreach (var format in styles.Conditions.Formats)
            { context.CancellationToken.ThrowIfCancellationRequested(); await Differential(format).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (styles.IndexedColors.ShouldWrite)
        {
            await writer.WriteStartElementAsync(null, "colors", Main).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "indexedColors", Main).ConfigureAwait(false);
            for (var index = 0; index < XlsxIndexedColors.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "rgbColor", Main).ConfigureAwait(false);
                var rgb = styles.IndexedColors[index];
                // Indexed colors use a zero high byte, independently of direct cell ARGB colors.
                await Attribute(writer, "rgb", "00" + rgb.ToString("X6", CultureInfo.InvariantCulture)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        async Task StartTable(string name, int count)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            await Attribute(writer, "count", Invariant(count)).ConfigureAwait(false);
        }

        async Task NumberFormat(int id, NumberFormatPicture picture)
        {
            await writer.WriteStartElementAsync(null, "numFmt", Main).ConfigureAwait(false);
            await Attribute(writer, "numFmtId", Invariant(id)).ConfigureAwait(false);
            await Attribute(writer, "formatCode", XlsxWriter.EscapeName(picture.StandardCode)).ConfigureAwait(false);
            if (picture.ExtendedCode is { } code)
            { await writer.WriteAttributeStringAsync("x16r2", "formatCode16", ExtendedNumberFormat, XlsxWriter.EscapeName(code)).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }

        async Task Border(BorderSpec border, int? bottomIndex)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "border", Main).ConfigureAwait(false);
            if (border.DiagonalUp) { await Attribute(writer, "diagonalUp", "1").ConfigureAwait(false); }
            if (border.DiagonalDown) { await Attribute(writer, "diagonalDown", "1").ConfigureAwait(false); }
            await Side("left", border.Left, null).ConfigureAwait(false);
            await Side("right", border.Right, null).ConfigureAwait(false);
            await Side("top", border.Top, null).ConfigureAwait(false);
            await Side("bottom", border.Bottom, bottomIndex).ConfigureAwait(false);
            await Side("diagonal", border.Diagonal, null).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }

        async Task Side(string name, BorderSide side, int? paletteIndex)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            if (side.Style != "none") { await Attribute(writer, "style", side.Style).ConfigureAwait(false); }
            if (paletteIndex is { } index)
            {
                await writer.WriteStartElementAsync(null, "color", Main).ConfigureAwait(false);
                await Attribute(writer, "indexed", Invariant(index)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            else if (side.Color is { } color) { await Color(writer, "color", color).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }

        async Task Differential(DifferentialFormat format)
        {
            await writer.WriteStartElementAsync(null, "dxf", Main).ConfigureAwait(false);
            var font = format.Font;
            if (font.Latin.Bold is not null || font.Latin.Italic is not null || font.Strike is not null || font.Color is not null || font.AutomaticColor is not null || font.UnderlineType is not null)
            {
                await writer.WriteStartElementAsync(null, "font", Main).ConfigureAwait(false);
                if (font.Latin.Bold is { } bold) { await FontValue("b", bold ? "1" : "0").ConfigureAwait(false); }
                if (font.Latin.Italic is { } italic) { await FontValue("i", italic ? "1" : "0").ConfigureAwait(false); }
                if (font.Strike is { } strike) { await FontValue("strike", strike ? "1" : "0").ConfigureAwait(false); }
                if (font.UnderlineType is { } underline) { await FontValue("u", underline).ConfigureAwait(false); }
                await TextColor(writer, font.Color, font.AutomaticColor).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (format.NumberFormat is { } number)
            {
                var picture = number.Id == 0 ? new NumberFormatPicture("General", null) : pictures[number.Id - 164];
                await NumberFormat(number.Id, picture).ConfigureAwait(false);
            }
            if (format.Fill is { } fill)
            {
                await writer.WriteStartElementAsync(null, "fill", Main).ConfigureAwait(false);
                await writer.WriteStartElementAsync(null, "patternFill", Main).ConfigureAwait(false);
                await Attribute(writer, "patternType", fill == "none" ? "none" : "solid").ConfigureAwait(false);
                if (fill != "none")
                { await Color(writer, "fgColor", fill).ConfigureAwait(false); await Color(writer, "bgColor", fill).ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (format.Left is not null || format.Right is not null || format.Top is not null || format.Bottom is not null || format.Diagonal is not null)
            {
                await writer.WriteStartElementAsync(null, "border", Main).ConfigureAwait(false);
                if (format.Diagonal is { } diagonal)
                {
                    await Attribute(writer, "diagonalUp", diagonal.Up ? "1" : "0").ConfigureAwait(false);
                    await Attribute(writer, "diagonalDown", diagonal.Down ? "1" : "0").ConfigureAwait(false);
                }
                await ConditionalSide("left", format.Left).ConfigureAwait(false);
                await ConditionalSide("right", format.Right).ConfigureAwait(false);
                await ConditionalSide("top", format.Top).ConfigureAwait(false);
                await ConditionalSide("bottom", format.Bottom).ConfigureAwait(false);
                if (format.Diagonal is { } paint) { await ConditionalSide("diagonal", paint.Paint).ConfigureAwait(false); }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            if (format.Protection is { } protection) { await Protection(protection).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        async Task Protection(CellProtection protection)
        {
            await writer.WriteStartElementAsync(null, "protection", Main).ConfigureAwait(false);
            await Attribute(writer, "locked", protection.Locked ? "1" : "0").ConfigureAwait(false);
            await Attribute(writer, "hidden", protection.FormulaHidden ? "1" : "0").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        async Task FontValue(string name, string value)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            await Attribute(writer, "val", value).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        async Task ConditionalSide(string name, BorderSide? side)
        {
            if (side is null) { return; }
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            await Attribute(writer, "style", side.Style).ConfigureAwait(false);
            if (side.Color is { } color) { await Color(writer, "color", color).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }

        async Task Format(CellFormat format, bool cell)
        {
            var protection = format.Protection != CellProtection.Default
                || cell && styles.Formats[styles.NativeFormat(styles.NamedStyles[format.BaseStyle].Format)].Protection != CellProtection.Default;
            await writer.WriteStartElementAsync(null, "xf", Main).ConfigureAwait(false);
            await Attribute(writer, "numFmtId", Invariant(format.NumberFormat?.Id ?? 0)).ConfigureAwait(false);
            await Attribute(writer, "fontId", Invariant(format.Font)).ConfigureAwait(false);
            await Attribute(writer, "fillId", Invariant(format.Fill)).ConfigureAwait(false);
            var border = format.IndexedBottom is { } index ? indexedBorders[(format.Border, index)] : format.Border;
            await Attribute(writer, "borderId", Invariant(border)).ConfigureAwait(false);
            if (cell)
            {
                var inheritNormalFont = format.InheritNormalFont && format.Font == styles.Formats[0].Font;
                await Attribute(writer, "xfId", Invariant(inheritNormalFont ? 0 : format.BaseStyle)).ConfigureAwait(false);
                var inheritFont = inheritNormalFont || format.InheritNamedFont
                    && format.Font == styles.Formats[styles.NativeFormat(styles.NamedStyles[format.BaseStyle].Format)].Font;
                await Attribute(writer, "applyFont", inheritFont ? "0" : "1").ConfigureAwait(false);
                await Attribute(writer, "applyFill", format.InheritNamedFill ? "0" : "1").ConfigureAwait(false);
                await Attribute(writer, "applyBorder", format.InheritNamedBorder ? "0" : "1").ConfigureAwait(false);
                await Attribute(writer, "applyAlignment", "1").ConfigureAwait(false);
                await Attribute(writer, "applyNumberFormat", format.InheritNamedPicture ? "0" : "1").ConfigureAwait(false);
                if (protection) { await Attribute(writer, "applyProtection", "1").ConfigureAwait(false); }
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
            if (protection) { await Protection(format.Protection).ConfigureAwait(false); }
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
        await TextColor(writer, font.Color, font.AutomaticColor).ConfigureAwait(false);
        await Value(run ? "rFont" : "name", XlsxWriter.EscapeName(font.Name)).ConfigureAwait(false);
        if (font.Family is { } family) { await Value("family", Invariant((int)family)).ConfigureAwait(false); }

        async Task Value(string name, string value)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            await Attribute(writer, "val", value).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    private static async Task TextColor(XmlWriter writer, string? color, bool? automatic)
    {
        if (automatic == true)
        {
            await writer.WriteStartElementAsync(null, "color", Main).ConfigureAwait(false);
            await Attribute(writer, "auto", "1").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        else if (color is not null || automatic == false)
        { await Color(writer, "color", color ?? "FF000000").ConfigureAwait(false); }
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
