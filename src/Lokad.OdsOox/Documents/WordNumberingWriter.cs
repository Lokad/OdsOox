using System.Globalization;
using System.Text;
using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal sealed class WordNumberingWriter(TextNumbering numbering, WriterHeadingDefaults? writerHeadings, ConversionContext context)
{
    public async Task WriteAsync(XmlWriter writer)
    {
        await Start(writer, "numbering").ConfigureAwait(false);
        foreach (var (id, picture) in numbering.PictureBullets)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await WritePictureAsync(writer, id, picture).ConfigureAwait(false);
        }
        var historical = numbering.HistoricalContinuation;
        var historicalAbstractId = numbering.Patterns.Count;
        using var historicalLevels = historical is null ? null : new XmlSnapshotBuffer(context,
            capacity => numbering.AdmitScratch(checked(32768 + capacity * 2L)),
            "A historical list's editable numbering template exceeds managed buffer capacity.");
        foreach (var pattern in numbering.Patterns)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await WriteAbstractStartAsync(writer, pattern, pattern.Id).ConfigureAwait(false);
            if (historicalLevels is not null && ReferenceEquals(pattern, historical?.Pattern))
            {
                // Both native abstracts have the same formatting. Resolve it and
                // report source diagnostics once, then write the same level XML twice.
                await SaveLevelsAsync(historicalLevels, pattern).ConfigureAwait(false);
                await WriteSavedLevelsAsync(writer, historicalLevels).ConfigureAwait(false);
            }
            else { await WriteLevelsAsync(writer, pattern).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (historical is not null && historicalLevels is not null)
        {
            await WriteAbstractStartAsync(writer, historical.Pattern, historicalAbstractId).ConfigureAwait(false);
            await WriteSavedLevelsAsync(writer, historicalLevels).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        foreach (var instance in numbering.Instances)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await Start(writer, "num").ConfigureAwait(false);
            await Attribute(writer, "numId", Invariant(instance.Id)).ConfigureAwait(false);
            await Value(writer, "abstractNumId",
                Invariant(ReferenceEquals(instance, historical) ? historicalAbstractId : instance.AbstractId)).ConfigureAwait(false);
            Dictionary<(WordRunFormat, WordLabelScripts, string?), WordRunFormat>? fonts = null;
            for (var level = 0; level < instance.Starts.Count; level++)
            {
                await Start(writer, "lvlOverride").ConfigureAwait(false);
                await Attribute(writer, "ilvl", Invariant(level)).ConfigureAwait(false);
                await Value(writer, "startOverride", Invariant(instance.Starts[level])).ConfigureAwait(false);
                if (instance.OutputOverride(level) is { } definition)
                {
                    fonts ??= new(instance.Starts.Count);
                    await WriteLevelAsync(writer, level, definition, instance.IsRightToLeft(level), fonts, null).ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task WritePictureAsync(XmlWriter writer, int id, ListPictureBullet picture)
    {
        const string vml = "urn:schemas-microsoft-com:vml";
        const string office = "urn:schemas-microsoft-com:office:office";
        await Start(writer, "numPicBullet").ConfigureAwait(false);
        await Attribute(writer, "numPicBulletId", Invariant(id)).ConfigureAwait(false);
        await Start(writer, "pict").ConfigureAwait(false);
        await writer.WriteStartElementAsync("v", "shape", vml).ConfigureAwait(false);
        var size = string.Create(CultureInfo.InvariantCulture, $"width:{picture.Width / 20m:0.##}pt;height:{picture.Height / 20m:0.##}pt");
        await writer.WriteAttributeStringAsync(null, "style", null, size).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("o", "bullet", office, "t").ConfigureAwait(false);
        await writer.WriteStartElementAsync("v", "imagedata", vml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("r", "id", Relationships, picture.Image.Relationship).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task WriteAbstractStartAsync(XmlWriter writer, WordListPattern pattern, int id)
    {
        await Start(writer, "abstractNum").ConfigureAwait(false);
        await Attribute(writer, "abstractNumId", Invariant(id)).ConfigureAwait(false);
        await Value(writer, "multiLevelType", "multilevel").ConfigureAwait(false);
        await Value(writer, "name", pattern.OutputName).ConfigureAwait(false);
    }

    private async Task WriteLevelsAsync(XmlWriter writer, WordListPattern pattern)
    {
        // Reused policies need one resolution and one loss diagnostic per pattern.
        var fonts = new Dictionary<(WordRunFormat, WordLabelScripts, string?), WordRunFormat>(pattern.Levels.Count);
        for (var index = 0; index < pattern.Levels.Count; index++)
        {
            var paragraphStyle = ReferenceEquals(pattern, writerHeadings?.Outline) ? WriterHeadingDefaults.HeadingId(index) : null;
            await WriteLevelAsync(writer, index, pattern.Levels[index], false, fonts, paragraphStyle).ConfigureAwait(false);
        }
    }

    private async Task SaveLevelsAsync(XmlSnapshotBuffer buffer, WordListPattern pattern)
    {
        await using var writer = XmlWriter.Create(buffer, new XmlWriterSettings
        {
            Async = true, Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize,
            OmitXmlDeclaration = true
        });
        try
        {
            // The wrapper supplies the namespace without adding declarations to each copied level.
            await Start(writer, "abstractNum").ConfigureAwait(false);
            await WriteLevelsAsync(writer, pattern).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
        }
        catch { buffer.Abort(); throw; }
    }

    private async Task WriteSavedLevelsAsync(XmlWriter writer, XmlSnapshotBuffer buffer)
    {
        using var stream = buffer.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit });
        await reader.ReadAsync().ConfigureAwait(false);
        await reader.ReadAsync().ConfigureAwait(false);
        while (reader.NodeType == XmlNodeType.Element)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteNodeAsync(reader, false).ConfigureAwait(false);
        }
    }

    private async Task WriteLevelAsync(XmlWriter writer, int index, WordListLevel level, bool rightToLeft, Dictionary<(WordRunFormat, WordLabelScripts, string?), WordRunFormat> fonts, string? paragraphStyle)
    {
        await Start(writer, "lvl").ConfigureAwait(false);
        await Attribute(writer, "ilvl", Invariant(index)).ConfigureAwait(false);
        await Value(writer, "start", Invariant(level.Start)).ConfigureAwait(false);
        // Word readers treat native bullet labels as one UTF-16 character. A static
        // decimal-format template preserves affixes and supplementary-plane glyphs.
        var format = level.Format == "bullet" && level.Text.Length != 1 || level.CustomLabel && level.Format == "none" && level.Text.Length != 0 ? "decimal" : level.Format;
        await Value(writer, "numFmt", format).ConfigureAwait(false);
        if (paragraphStyle is not null) { await Value(writer, "pStyle", paragraphStyle).ConfigureAwait(false); }
        await Value(writer, "suff", level.Layout.Suffix).ConfigureAwait(false);
        await Value(writer, "lvlText", level.Text).ConfigureAwait(false);
        if (level.PictureId is { } pictureId) { await Value(writer, "lvlPicBulletId", Invariant(pictureId)).ConfigureAwait(false); }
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
