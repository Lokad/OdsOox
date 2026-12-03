using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record DocumentFootnoteSeparator(int Thickness, decimal Percentage, string Color, string Alignment, int Before, int After, bool LineEnabled)
{
    public static async Task<DocumentFootnoteSeparator?> ReadAsync(XmlPart xml, OdtStyleReader lengths, ConversionContext context)
    {
        const string style = OdtStyleReader.Style;
        var r = xml.Reader;
        var thickness = Length("width"); var before = Length("distance-before-sep"); var after = Length("distance-after-sep");
        var color = r.GetAttribute("color", style)?.Trim();
        if (color is not null && !OdfLexical.TryRgbColor(color, out color)) { context.Invalid("A footnote separator color is invalid."); }
        var alignment = r.GetAttribute("adjustment", style)?.Trim() ?? "left";
        if (alignment is not ("left" or "center" or "right")) { context.Invalid("The footnote separator alignment is invalid."); }
        var kind = r.GetAttribute("line-style", style)?.Trim();
        if (kind is not (null or "none" or "solid" or "dotted" or "dash" or "long-dash" or "dot-dash" or "dot-dot-dash" or "wave"))
        { context.Invalid("The footnote separator line style is invalid."); }
        decimal? percentage = null;
        var excessPrecision = false;
        if (r.GetAttribute("rel-width", style) is { } raw)
        {
            var token = raw.AsSpan().Trim(" \t\r\n");
            if (token.IsEmpty || token[^1] != '%') { context.Invalid("The footnote separator relative width is invalid."); }
            var number = token[..^1];
            if (OdfLexical.SignedDecimal(number, context.CancellationToken) != DecimalSyntax.Valid
                || number[0] == '-' && number.IndexOfAnyInRange('1', '9') >= 0)
            { context.Invalid("The footnote separator relative width is invalid."); }
            if (!decimal.TryParse(token[..^1], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value))
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The footnote separator percentage exceeds native numeric representation bounds."); }
            percentage = value;
            var point = number.IndexOf('.');
            excessPrecision = point >= 0 && number[(point + 1)..].TrimEnd('0').Length > 1;
        }
        xml.CheckAttributes((style, "width"), (style, "rel-width"), (style, "color"), (style, "adjustment"),
            (style, "distance-before-sep"), (style, "distance-after-sep"), (style, "line-style"));
        await lengths.ReadEmptyAsync(xml).ConfigureAwait(false);
        if (thickness is null || before is null || after is null || color is null || percentage is null || kind is null)
        { context.Unsupported("An incomplete footnote separator has no qualified mapping; lossy conversion retains the inherited or native separator default."); return null; }
        if (percentage > 100 || excessPrecision)
        { context.Unsupported("This footnote separator width is outside the qualified native 0..100% tenth-percent profile; the native default separator is retained."); return null; }
        if (kind is not ("none" or "solid"))
        { context.Unsupported("Patterned footnote separator lines have no qualified native mapping; lossy conversion retains a solid line."); }
        return new(thickness.Value, percentage.Value, color, alignment, before.Value, after.Value, kind != "none");

        int? Length(string name)
        {
            if (r.GetAttribute(name, style) is not { } text) { return null; }
            var token = text.AsSpan().Trim(" \t\r\n");
            if (token.Length < 3 || OdfLexical.SignedDecimal(token[..^2], context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("A footnote separator length is invalid."); }
            var length = lengths.Length(text.Trim(), 20, true);
            if (length > 31680) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Footnote separator dimensions exceed the native page range."); }
            if (length < 0) { context.Unsupported("Negative footnote separator dimensions or spacing have no qualified native mapping and become zero."); return 0; }
            return length;
        }
    }

    public async Task WriteAsync(XmlWriter writer, bool continuation, int? firstLineCharacters, ConversionContext context)
    {
        await DocxWriter.Start(writer, "p").ConfigureAwait(false);
        var font = new WordRunFormat
        {
            Size = new(2, FontSizeKind.Absolute), ComplexSize = new(2, FontSizeKind.Absolute), Hidden = false,
            Bold = false, Italic = false, Strike = WordStrikethrough.Off, Underline = WordUnderline.Off,
            Background = new(null), Position = new(TextPositionKind.Percentage, 0, 100)
        };
        await DocxWriter.WriteParagraphPropertiesAsync(writer, null, new()
        {
            Before = Before, After = After, Left = 0, Right = 0, FirstLine = 0, KeepNext = true, KeepLines = true,
            ContextualSpacing = false, Direction = ParagraphDirection.LeftToRight, LineSpacing = new(1, WordLineSpacingRule.Exact),
            Background = new(null), Alignment = "left"
        }, null, null, false, font, firstLineCharacters, null, context).ConfigureAwait(false);
        await DocxWriter.Start(writer, "r").ConfigureAwait(false);
        // Word's horizontal rule has a 2.5pt baseline inset. Lower the rule itself
        // so the surrounding paragraph spacing applies to its visible boundary.
        await DocxWriter.WriteRunPropertiesAsync(writer, font, null, -5, false, null, false, context).ConfigureAwait(false);
        // Word's native horizontal-rule percentage is live; its cached CSS width is not.
        await DocxWriter.Start(writer, "pict").ConfigureAwait(false);
        await writer.WriteStartElementAsync("v", "rect", "urn:schemas-microsoft-com:vml").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "id", null, continuation ? "OdsOoxFootnoteContinuationSeparator" : "OdsOoxFootnoteSeparator").ConfigureAwait(false);
        await Attr("style", "width:0pt;height:" + (Thickness / 20m).ToString(CultureInfo.InvariantCulture) + "pt").ConfigureAwait(false);
        await Office("hr", "t").ConfigureAwait(false); await Office("hrstd", "t").ConfigureAwait(false);
        await Office("hrnoshade", "t").ConfigureAwait(false); await Office("hrpct", (Percentage * 10).ToString("0", CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await Office("hralign", Alignment).ConfigureAwait(false);
        await Attr("filled", LineEnabled ? "t" : "f").ConfigureAwait(false);
        await Attr("fillcolor", "#" + Color).ConfigureAwait(false); await Attr("stroked", "f").ConfigureAwait(false);
        for (var index = 0; index < 4; index++) { await writer.WriteEndElementAsync().ConfigureAwait(false); }

        Task Attr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task Office(string name, string value) => writer.WriteAttributeStringAsync("o", name, "urn:schemas-microsoft-com:office:office", value);
    }
}
