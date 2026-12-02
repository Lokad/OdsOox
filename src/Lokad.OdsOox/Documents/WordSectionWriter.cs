using System.Globalization;
using System.Numerics;
using System.Xml;

namespace Lokad.OdsOox;

internal static class WordSectionWriter
{
    public static async Task WriteAsync(XmlWriter writer, NativeSection section, DocumentNotes notes, DocumentLineNumbering? lineNumbers, bool mirrorMargins, bool formModeDeclared, bool pageWideFootnotes, bool omitInactiveRevisionAliases, ConversionContext context)
    {
        var page = section.Page;
        await DocxWriter.Start(writer, "sectPr").ConfigureAwait(false);
        var bindings = page.HeaderFooter;
        var firstPage = section.FirstPage && bindings?.First == true;
        // Column-only sections retain the preceding page's header/footer selection.
        // Redefining first-page bindings here can replace an already active page header.
        if (bindings is not null && section.Start != "continuous")
        {
            foreach (var (footer, type, story) in new[]
            {
                (false, "default", bindings.Header), (false, "even", bindings.HeaderEven), (false, "first", bindings.HeaderFirst),
                (true, "default", bindings.Footer), (true, "even", bindings.FooterEven), (true, "first", bindings.FooterFirst)
            })
            {
                if (omitInactiveRevisionAliases && (type == "even" || type == "first" && !firstPage)
                    && story is { Type: "default", Revisions: not null })
                { continue; }
                if (story?.Display == true && (type != "first" || firstPage)) { story.Referenced = true; }
                await DocxWriter.Start(writer, footer ? "footerReference" : "headerReference").ConfigureAwait(false);
                await DocxWriter.Attribute(writer, "type", type).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync("r", "id", DocxWriter.Relationships, story?.Display == true ? story.Relationship : footer ? "footer0" : "header0").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        await notes.WritePropertiesAsync(writer).ConfigureAwait(false);
        await DocxWriter.Value(writer, "type", section.Start).ConfigureAwait(false);
        await DocxWriter.Start(writer, "pgSz").ConfigureAwait(false);
        await Attribute("w", page.Width).ConfigureAwait(false); await Attribute("h", page.Height).ConfigureAwait(false);
        if (page.Landscape) { await DocxWriter.Attribute(writer, "orient", "landscape").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "pgMar").ConfigureAwait(false);
        var hasHeader = bindings is not null && new[] { bindings.Header, bindings.HeaderEven, bindings.HeaderFirst }.Any(s => s?.Display == true);
        var hasFooter = bindings is not null && new[] { bindings.Footer, bindings.FooterEven, bindings.FooterFirst }.Any(s => s?.Display == true);
        var top = page.Top + (hasHeader ? page.HeaderLayout?.Height ?? 0 : 0);
        var bottom = page.Bottom + (hasFooter ? page.FooterLayout?.Height ?? 0 : 0);
        if ((long)top + bottom >= page.Height) { context.Invalid("Headers, footers and page margins leave no positive body height."); }
        // ODF stores the gutter inside the physical margin; Word adds it to a base margin.
        // Mirroring forbids a top-gutter policy. SelectPage diagnoses this lossy flattening.
        var gutter = mirrorMargins && page.GutterAtTop ? 0 : page.Gutter;
        var nativeTop = top - (page.GutterAtTop ? gutter : 0);
        var nativeLeft = page.Left - (!page.GutterAtTop && !page.RightGutter ? gutter : 0);
        var nativeRight = page.Right - (!page.GutterAtTop && page.RightGutter ? gutter : 0);
        foreach (var (name, value) in new[] { ("top", nativeTop), ("right", nativeRight), ("bottom", bottom), ("left", nativeLeft), ("header", hasHeader ? page.Top : 0), ("footer", hasFooter ? page.Bottom : 0), ("gutter", gutter) })
        { await Attribute(name, value).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        if (page.Borders is { } borders) { await borders.WriteAsync(writer).ConfigureAwait(false); }
        if (lineNumbers?.Enabled == true)
        {
            await DocxWriter.Start(writer, "lnNumType").ConfigureAwait(false);
            await Attribute("countBy", lineNumbers.Increment).ConfigureAwait(false);
            if (lineNumbers.Distance is { } distance) { await Attribute("distance", distance).ConfigureAwait(false); }
            await DocxWriter.Attribute(writer, "restart", lineNumbers.Restart ? "newPage" : "continuous").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (page.NumberFormat is not null || section.NumberStart is not null)
        {
            await DocxWriter.Start(writer, "pgNumType").ConfigureAwait(false);
            if (page.NumberFormat is { } format) { await DocxWriter.Attribute(writer, "fmt", format).ConfigureAwait(false); }
            if (section.NumberStart is { } start) { await Attribute("start", start).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        var columns = section.Columns;
        var available = page.Width - page.Left - page.Right;
        await DocxWriter.Start(writer, "cols").ConfigureAwait(false);
        if (columns.Separator) { await DocxWriter.Attribute(writer, "sep", "1").ConfigureAwait(false); }
        if (columns.Weights.Length == 0)
        {
            if ((long)columns.Gap * (columns.Count - 1) + columns.Count > available) { Limit(); }
            await Attribute("num", columns.Count).ConfigureAwait(false); await Attribute("space", columns.Gap).ConfigureAwait(false);
        }
        else
        {
            BigInteger total = 0;
            foreach (var column in columns.Weights) { context.CancellationToken.ThrowIfCancellationRequested(); total += WeightUnits(column.Weight); }
            await DocxWriter.Attribute(writer, "equalWidth", "0").ConfigureAwait(false);
            // Word requires this even for unequal columns, contrary to the base standard.
            await Attribute("num", columns.Count).ConfigureAwait(false);
            BigInteger cumulative = 0;
            var consumed = 0;
            for (var index = 0; index < columns.Weights.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var column = columns.Weights[index];
                cumulative += WeightUnits(column.Weight);
                var boundary = BigInteger.DivRem(cumulative * available, total, out var remainder);
                if (remainder * 2 >= total) { boundary++; }
                var share = (int)boundary - consumed;
                consumed = (int)boundary;
                var width = (long)share - column.Left - column.Right;
                if (width < 1) { Limit(); }
                var space = index + 1 < columns.Weights.Length ? checked(column.Right + columns.Weights[index + 1].Left) : 0;
                await DocxWriter.Start(writer, "col").ConfigureAwait(false);
                await Attribute("w", (int)width).ConfigureAwait(false); await Attribute("space", space).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        // Every native section needs its own policy when form mode is enforced.
        if (formModeDeclared) { await DocxWriter.Value(writer, "formProt", section.Protected ? "1" : "0").ConfigureAwait(false); }
        if (page.Vertical is { } vertical) { await DocxWriter.Value(writer, "vAlign", vertical).ConfigureAwait(false); }
        if (bindings is not null && section.Start != "continuous") { await DocxWriter.Value(writer, "titlePg", firstPage ? "1" : "0").ConfigureAwait(false); }
        if (page.RightGutter) { await DocxWriter.Value(writer, "rtlGutter", "1").ConfigureAwait(false); }
        if (page.LinePitch is { } pitch)
        {
            if (pitch > page.Height - top - bottom)
            { context.Unsupported("The line grid exceeds the native body height. Lossy conversion omits the grid."); }
            else
            {
                await DocxWriter.Start(writer, "docGrid").ConfigureAwait(false);
                await DocxWriter.Attribute(writer, "type", "lines").ConfigureAwait(false);
                await Attribute("linePitch", pitch).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        if (pageWideFootnotes)
        {
            // A page can span several continuous sections. Each must declare the same note width.
            await writer.WriteStartElementAsync("w15", "footnoteColumns", DocxWriter.Word2013).ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "val", "1").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string name, int value) => DocxWriter.Attribute(writer, name, value.ToString(CultureInfo.InvariantCulture));
        void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Text columns cannot fit the page body at native twip precision.");
    }

    // Decimal weights have at most 96 mantissa bits and scale 28. Common integer units
    // keep column boundaries exact without overflow or near-integer division drift.
    private static BigInteger WeightUnits(decimal value)
    {
        var bits = decimal.GetBits(value);
        var mantissa = (BigInteger)unchecked((uint)bits[0]) | (BigInteger)unchecked((uint)bits[1]) << 32 | (BigInteger)unchecked((uint)bits[2]) << 64;
        return mantissa * BigInteger.Pow(10, 28 - ((bits[3] >> 16) & 255));
    }
}
