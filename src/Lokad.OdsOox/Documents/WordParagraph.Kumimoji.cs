using System.Buffers;
using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class WordParagraph
{
    private const int MaximumKumimojiCharacters = 5;
    private bool collectingKumimoji;
    private long nextLetterScope;
    private int kumimojiSize;
    private List<KumimojiCharacter>? kumimoji;

    private async Task<int> ReadKumimojiAsync(ReadOnlyMemory<char> text, WordRunFormat format, string? id, WordHyperlink? hyperlink)
    {
        // The paragraph reservation covers the five retained scalars and their existing style bindings.
        var characters = kumimoji ??= new(MaximumKumimojiCharacters);
        var size = (format.AsianSize ?? format.Size)?.HalfPoints;
        var compatible = size is not null && format.CharacterSpacing is null or 0
            && format.Position is not ({ Automatic: true } or { NeedsFont: true });
        var offset = 0;
        while (offset < text.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (Rune.DecodeFromUtf16(text.Span[offset..], out var rune, out var count) != OperationStatus.Done)
            { context.Invalid("A text run contains an incomplete Unicode scalar."); }
            if (characters.Count == MaximumKumimojiCharacters)
            {
                // A mark after the fifth scalar can still belong to the last glyph.
                var separate = !AttachesToPreviousGlyph(rune);
                if (!separate) { ReportUnqualifiedKumimoji(); }
                await WriteKumimojiAsync(separate).ConfigureAwait(false);
                break;
            }
            if (!compatible || !IsFullwidthKumimojiCharacter(rune) || characters.Count != 0 && size != kumimojiSize)
            {
                ReportUnqualifiedKumimoji();
                await WriteKumimojiAsync(false).ConfigureAwait(false);
                break;
            }
            kumimojiSize = size.GetValueOrDefault();
            characters.Add(new(rune, format, id, hyperlink));
            offset += count;
        }
        return offset;
    }

    private async Task WriteKumimojiAsync(bool combine)
    {
        collectingKumimoji = false;
        if (kumimoji is not { Count: > 0 } characters) { return; }
        if (combine) { nativeCombination = WordTextCombination.Kumimoji(combinationIds.Next(), characters.Count, kumimojiSize); }
        foreach (var character in characters)
        {
            await AppendRunAsync(character.Value.ToString().AsMemory(), character.Format, character.Style, character.Link, false).ConfigureAwait(false);
        }
        await FlushRunAsync().ConfigureAwait(false);
        nativeCombination = null;
        characters.Clear();
    }

    private void ReportUnqualifiedKumimoji()
        => context.Unsupported("This Kumimoji prefix cannot be placed in one native Word cell; its text is retained as ordinary runs.");

    private static bool AttachesToPreviousGlyph(Rune rune)
        => rune.Value is 0x200C or 0x200D || Rune.GetUnicodeCategory(rune)
            is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;

    private static bool IsFullwidthKumimojiCharacter(Rune rune) => Rune.IsLetterOrDigit(rune) && rune.Value is
        >= 0x3041 and <= 0x309F or >= 0x30A1 and <= 0x30FF or >= 0x3105 and <= 0x312F
        or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF
        or >= 0xFF10 and <= 0xFF19 or >= 0xFF21 and <= 0xFF3A or >= 0xFF41 and <= 0xFF5A
        or >= 0x20000 and <= 0x2A6DF or >= 0x2F800 and <= 0x2FA1F;

    private readonly record struct KumimojiCharacter(Rune Value, WordRunFormat Format, string? Style, WordHyperlink? Link);
}
