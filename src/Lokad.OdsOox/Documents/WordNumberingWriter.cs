using System.Globalization;
using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal sealed class WordNumberingWriter(TextNumbering numbering, ConversionContext context)
{
    public async Task WriteAsync(XmlWriter writer)
    {
        await Start(writer, "numbering").ConfigureAwait(false);
        foreach (var pattern in numbering.Patterns)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await Start(writer, "abstractNum").ConfigureAwait(false);
            await Attribute(writer, "abstractNumId", Invariant(pattern.Id)).ConfigureAwait(false);
            await Value(writer, "multiLevelType", "multilevel").ConfigureAwait(false);
            await Value(writer, "name", pattern.OutputName).ConfigureAwait(false);
            // One pattern has at most nine levels. Reused policies need one resolution
            // and one loss diagnostic, independent of generated native level templates.
            var fonts = new Dictionary<(WordRunFormat, WordLabelScripts, string?), WordRunFormat>(pattern.Levels.Count);
            for (var index = 0; index < pattern.Levels.Count; index++)
            {
                await WriteLevelAsync(writer, index, pattern.Levels[index], false, fonts).ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        foreach (var instance in numbering.Instances)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await Start(writer, "num").ConfigureAwait(false);
            await Attribute(writer, "numId", Invariant(instance.Id)).ConfigureAwait(false);
            await Value(writer, "abstractNumId", Invariant(instance.AbstractId)).ConfigureAwait(false);
            Dictionary<(WordRunFormat, WordLabelScripts, string?), WordRunFormat>? fonts = null;
            for (var level = 0; level < instance.Starts.Count; level++)
            {
                await Start(writer, "lvlOverride").ConfigureAwait(false);
                await Attribute(writer, "ilvl", Invariant(level)).ConfigureAwait(false);
                await Value(writer, "startOverride", Invariant(instance.Starts[level])).ConfigureAwait(false);
                if (instance.OutputOverride(level) is { } definition)
                {
                    fonts ??= new(instance.Starts.Count);
                    await WriteLevelAsync(writer, level, definition, instance.IsRightToLeft(level), fonts).ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private async Task WriteLevelAsync(XmlWriter writer, int index, WordListLevel level, bool rightToLeft, Dictionary<(WordRunFormat, WordLabelScripts, string?), WordRunFormat> fonts)
    {
        await Start(writer, "lvl").ConfigureAwait(false);
        await Attribute(writer, "ilvl", Invariant(index)).ConfigureAwait(false);
        await Value(writer, "start", Invariant(level.Start)).ConfigureAwait(false);
        // Word readers treat native bullet labels as one UTF-16 character. A static
        // decimal-format template preserves affixes and supplementary-plane glyphs.
        var format = level.Format == "bullet" && level.Text.Length != 1 || level.CustomLabel && level.Format == "none" && level.Text.Length != 0 ? "decimal" : level.Format;
        await Value(writer, "numFmt", format).ConfigureAwait(false);
        await Value(writer, "suff", level.Layout.Suffix).ConfigureAwait(false);
        await Value(writer, "lvlText", level.Text).ConfigureAwait(false);
        var firstLine = level.Layout.FirstLine;
        if (level.Layout.LegacyPositioning && level.Text.Length != 0)
        {
            firstLine = level.Layout.LegacyFirstLine(rightToLeft, 0, context);
            await Start(writer, "legacy").ConfigureAwait(false);
            await Attribute(writer, "legacy", "1").ConfigureAwait(false);
            // Word discards levels with a negative legacyIndent. Signed positions
            // are already represented by the native paragraph indents.
            await Attribute(writer, "legacyIndent", Invariant(Math.Max(0, level.Layout.LegacyIndent))).ConfigureAwait(false);
            await Attribute(writer, "legacySpace", Invariant(level.Layout.MinimumLabelDistance)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await Value(writer, "lvlJc", level.Layout.Alignment).ConfigureAwait(false);
        await WriteParagraphPropertiesAsync(writer, null, new() { Left = level.Layout.Left, FirstLine = firstLine }, new(null, index, level.Layout), null, false, context).ConfigureAwait(false);
        var scripts = level.Font.ScriptsForLabel(level.Text, context);
        var caseText = level.Font.TextTransform == OdtTextTransform.Uppercase ? level.Text : null;
        var key = (level.Font, scripts, caseText);
        if (!fonts.TryGetValue(key, out var font))
        {
            level.Font.ValidateLanguages(context);
            font = level.Font.ForLabel(scripts, context).ForTextCase(level.Text, context);
            fonts.Add(key, font);
        }
        await WriteRunPropertiesAsync(writer, font, null, context).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
