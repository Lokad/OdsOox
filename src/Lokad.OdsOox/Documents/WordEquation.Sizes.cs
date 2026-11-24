using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal enum MathArgumentRole { None, Fraction, Diagonal, Index, Limit, Degree, Brace }

    [Flags]
    private enum MathSettings { None = 0, Sizes = 1, Serif = 2, SansSerif = 4, Monospace = 8 }

    private readonly record struct MathSourceSettings(MathSourceSizes Sizes, MathSourceFonts Fonts);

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

    private static async Task<MathSourceSettings> ReadSourceSettingsAsync(XmlPart xml, MathSettings requested, Action<long> admit,
        IMemoryBudget budget, ConversionContext context)
    {
        var sizes = MathSourceSizes.Default;
        MathSourceFonts fonts = default;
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
            var readSizes = (requested & MathSettings.Sizes) != 0;
            var slot = reader.GetAttribute("name", OdfSettings.Config) switch
            {
                "BaseFontHeight" when readSizes => 1,
                "RelativeFontHeightIndices" when readSizes => 2,
                "RelativeFontHeightLimits" when readSizes => 4,
                "IsTextMode" when readSizes => 8,
                "CustomFontNameSerif" when (requested & MathSettings.Serif) != 0 => 16,
                "CustomFontNameSans" when (requested & MathSettings.SansSerif) != 0 => 32,
                "CustomFontNameFixed" when (requested & MathSettings.Monospace) != 0 => 64,
                _ => 0
            };
            if (slot == 0) { continue; }
            var expectedType = slot switch { 8 => "boolean", >= 16 => "string", _ => "short" };
            if ((seen & slot) != 0 || reader.GetAttribute("type", OdfSettings.Config) != expectedType)
            {
                context.Invalid(slot < 16 ? "An embedded formula size setting is duplicated or has the wrong scalar type."
                    : "An embedded formula font name is duplicated or has the wrong scalar type.");
            }
            seen |= slot;
            xml.CheckAttributes((OdfSettings.Config, "name"), (OdfSettings.Config, "type"));
            using var text = await OdfSettings.ReadScalarAsync(xml, budget, context).ConfigureAwait(false);
            if (slot >= 16)
            {
                var trimmed = text.Value.AsSpan().Trim(" \t\r\n");
                if (trimmed.IsEmpty) { continue; }
                admit(64 + trimmed.Length * 2L);
                var name = trimmed.Length == text.Value.Length ? text.Value : trimmed.ToString();
                fonts = slot switch
                {
                    16 => fonts with { Serif = name },
                    32 => fonts with { SansSerif = name },
                    _ => fonts with { Monospace = name }
                };
                continue;
            }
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
        return new(sizes, fonts);
    }

    private sealed partial class Parser
    {
        private MathSourceSettings? sourceSettings;
        private MathSettings loadedSettings;
        private bool hasMathSize;
        private bool hasMathVariant;

        public MathSourceSizes SourceSizes => sourceSettings?.Sizes ?? MathSourceSizes.Default;
        public MathSourceFonts SourceFonts => sourceSettings?.Fonts ?? default;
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

        private async Task ReadWriterSettingsAsync(string notation)
        {
            if (readSettings is null) { return; }
            var requested = hasMathSize ? MathSettings.Sizes : MathSettings.None;
            if (hasMathVariant) { requested |= WriterFontSettings(notation); }
            var missing = requested & ~loadedSettings;
            if (missing == MathSettings.None) { return; }
            var loaded = await readSettings(missing, Admit).ConfigureAwait(false);
            var fonts = loaded.Fonts;
            var earlier = SourceFonts;
            var sizes = (missing & MathSettings.Sizes) != 0 ? loaded.Sizes : SourceSizes;
            sourceSettings = new(sizes, new(fonts.Serif ?? earlier.Serif, fonts.SansSerif ?? earlier.SansSerif,
                fonts.Monospace ?? earlier.Monospace));
            loadedSettings |= missing;
        }
    }
}
