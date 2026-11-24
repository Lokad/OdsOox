using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal enum MathArgumentRole { None, Fraction, Diagonal, Index, Limit, Degree, Brace }

    internal readonly record struct MathSourceSizes(decimal Base, decimal Indices, decimal Limits, bool TextMode)
    {
        public static MathSourceSizes Default => new(24, 0.6m, 0.6m, false);

        private decimal Factor(decimal basis, MathArgumentRole role) => role switch
        {
            MathArgumentRole.None or MathArgumentRole.Diagonal => 1,
            MathArgumentRole.Fraction when !TextMode => 1,
            MathArgumentRole.Index or MathArgumentRole.Limit when basis <= Base / 3 => 1,
            MathArgumentRole.Limit or MathArgumentRole.Brace => Limits,
            _ => Indices
        };

        public decimal Apply(decimal basis, MathArgumentRole role) => Math.Min(3277m, basis * Factor(basis, role));
    }

    private static bool TryPositiveDecimal(ReadOnlySpan<char> text, out decimal value)
        => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value > 0;

    private static bool TryMathSize(ReadOnlySpan<char> text, out OdtFontSize size)
    {
        size = default;
        text = text.Trim(" \t\r\n");
        if (text.EndsWith("pt", StringComparison.Ordinal) && TryPositiveDecimal(text[..^2], out var points) && points <= 1638)
        { size = new(points * 2, FontSizeKind.Absolute); return true; }
        if (text.EndsWith('%') && TryPositiveDecimal(text[..^1], out var percent))
        { size = new(percent, FontSizeKind.Percentage); return true; }
        return false;
    }

    private static async Task<MathSourceSizes> ReadSourceSizesAsync(XmlPart xml, IMemoryBudget budget, ConversionContext context)
    {
        var sizes = MathSourceSizes.Default;
        var root = false;
        var settings = false;
        var configuration = -1;
        var seen = 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == configuration) { configuration = -1; }
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1) { settings = false; }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            if (reader.Depth == 0) { root = xml.Is(OdfPackage.Office, "document-settings"); }
            if (!root) { continue; }
            if (reader.Depth == 1) { settings = xml.Is(OdfPackage.Office, "settings") && !reader.IsEmptyElement; }
            if (!settings) { continue; }
            if (reader.Depth == 2 && xml.Is(OdfSettings.Config, "config-item-set")
                && reader.GetAttribute("name", OdfSettings.Config) == "ooo:configuration-settings" && !reader.IsEmptyElement)
            { configuration = reader.Depth; }
            if (configuration < 0 || reader.Depth != configuration + 1 || !xml.Is(OdfSettings.Config, "config-item")) { continue; }
            var slot = reader.GetAttribute("name", OdfSettings.Config) switch
            {
                "BaseFontHeight" => 1, "RelativeFontHeightIndices" => 2, "RelativeFontHeightLimits" => 4, "IsTextMode" => 8, _ => 0
            };
            if (slot == 0) { continue; }
            if ((seen & slot) != 0 || reader.GetAttribute("type", OdfSettings.Config) != (slot == 8 ? "boolean" : "short"))
            { context.Invalid("An embedded formula size setting is duplicated or has the wrong scalar type."); }
            seen |= slot;
            xml.CheckAttributes((OdfSettings.Config, "name"), (OdfSettings.Config, "type"));
            using var text = await OdfSettings.ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
            if (slot == 8)
            {
                if (!OdfLexical.TryBoolean(text.Value.AsSpan().Trim(" \t\r\n"), out var enabled))
                { context.Invalid("The embedded formula text mode must be a boolean."); }
                sizes = sizes with { TextMode = enabled };
                continue;
            }
            if (!short.TryParse(text.Value.AsSpan().Trim(" \t\r\n"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) || value <= 0)
            { context.Invalid("An embedded formula size setting must be a positive short integer."); }
            sizes = slot switch
            {
                1 => sizes with { Base = value * 2m },
                2 => sizes with { Indices = value / 100m },
                _ => sizes with { Limits = value / 100m }
            };
        }
        return sizes;
    }

    private sealed partial class Parser
    {
        private MathSourceSizes? sourceSizes;
        private bool hasMathSize;

        public MathSourceSizes SourceSizes => sourceSizes ?? MathSourceSizes.Default;
        public bool WriterSizing { get; private set; }

        private OdtFontSize? ReadMathSize(XmlPart xml)
        {
            if (xml.Reader.GetAttribute("mathsize") is not { } value) { return null; }
            if (!TryMathSize(value, out var size))
            {
                xml.Unsupported("This MathML font size has no qualified mapping; inherited sizing is retained.");
                return null;
            }
            hasMathSize = true;
            return size;
        }

        private async Task ReadWriterSizesAsync()
        {
            if (hasMathSize && sourceSizes is null && readSizes is not null)
            { sourceSizes = await readSizes().ConfigureAwait(false); }
        }
    }
}
