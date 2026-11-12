using System.Globalization;
using System.Numerics;
using System.Xml;

namespace Lokad.OdsOox;

internal static class WordSectionWriter
{
    public static async Task WriteAsync(XmlWriter writer, NativeSection section, ConversionContext context)
    {
        var page = section.Page;
        await DocxWriter.Start(writer, "sectPr").ConfigureAwait(false);
        await DocxWriter.Value(writer, "type", section.Start).ConfigureAwait(false);
        await DocxWriter.Start(writer, "pgSz").ConfigureAwait(false);
        await Attribute("w", page.Width).ConfigureAwait(false); await Attribute("h", page.Height).ConfigureAwait(false);
        if (page.Landscape) { await DocxWriter.Attribute(writer, "orient", "landscape").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "pgMar").ConfigureAwait(false);
        foreach (var (name, value) in new[] { ("top", page.Top), ("right", page.Right), ("bottom", page.Bottom), ("left", page.Left), ("header", 0), ("footer", 0), ("gutter", 0) })
        { await Attribute(name, value).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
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
        if (page.Vertical is { } vertical) { await DocxWriter.Value(writer, "vAlign", vertical).ConfigureAwait(false); }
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
