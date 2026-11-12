using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class WordParagraph : IDisposable
{
    private readonly XmlWriter writer;
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private readonly StringBuilder buffer;
    private readonly List<(int Depth, WordRunFormat Font, string? Style)> frames = [];
    private readonly WordRunFormat paragraphDefault;
    private readonly WordRunFormat textDefault;
    private WordRunFormat font;
    private string? style;
    private WordRunFormat? bufferedFont;
    private string? bufferedStyle;
    private (WordRunFormat Font, string? Style)? pendingSpace;
    private bool content;

    public WordParagraph(XmlWriter writer, WordRunFormat font, WordRunFormat paragraphDefault, WordRunFormat textDefault, IMemoryBudget budget, ConversionContext context)
    {
        this.writer = writer;
        this.font = font;
        this.paragraphDefault = paragraphDefault;
        this.textDefault = textDefault;
        this.context = context;
        reservation = context.Reserve(budget, 64 * 1024);
        buffer = new(4097);
    }

    public void Enter(int depth, WordRunFormat patch, string? id)
    {
        if (frames.Count == frames.Capacity)
        {
            var capacity = frames.Capacity == 0 ? 4 : checked(frames.Capacity * 2);
            context.Grow(reservation, checked(64 * 1024 + capacity * 1024L));
            frames.Capacity = capacity;
        }
        frames.Add((depth, font, style));
        font = font.Overlay(patch);
        style = id ?? style;
    }

    public void Exit(int depth)
    {
        if (frames.Count == 0 || frames[^1].Depth != depth) { return; }
        font = frames[^1].Font;
        style = frames[^1].Style;
        frames.RemoveAt(frames.Count - 1);
    }

    public async Task CharactersAsync(string text)
    {
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is not (' ' or '\t' or '\r' or '\n')) { continue; }
            await LiteralAsync(text.AsMemory(start, index - start)).ConfigureAwait(false);
            if (content && pendingSpace is null) { pendingSpace = (EffectiveFont, style); }
            start = index + 1;
        }
        await LiteralAsync(text.AsMemory(start)).ConfigureAwait(false);
    }

    private async Task LiteralAsync(ReadOnlyMemory<char> text)
    {
        if (text.Length == 0) { return; }
        await FlushSpaceAsync().ConfigureAwait(false);
        await AppendAsync(text, EffectiveFont, style).ConfigureAwait(false);
        content = true;
    }

    public async Task SpacesAsync(long count)
    {
        await FlushSpaceAsync().ConfigureAwait(false);
        // A repeated space token does not allocate an array proportional to the repetition.
        var spaces = new string(' ', (int)Math.Min(count, 4096));
        while (count > 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var length = (int)Math.Min(count, spaces.Length);
            await AppendAsync(spaces.AsMemory(0, length), EffectiveFont, style).ConfigureAwait(false);
            count -= length;
        }
        content = true;
    }

    public async Task TokenAsync(string token)
    {
        await FlushSpaceAsync().ConfigureAwait(false);
        await FlushAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "r").ConfigureAwait(false);
        await DocxWriter.WriteRunPropertiesAsync(writer, EffectiveFont, style).ConfigureAwait(false);
        await DocxWriter.Start(writer, token).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        content = true;
    }

    private async Task FlushSpaceAsync()
    {
        if (pendingSpace is not { } pending) { return; }
        pendingSpace = null;
        await AppendAsync(" ".AsMemory(), pending.Font, pending.Style).ConfigureAwait(false);
    }

    private async Task AppendAsync(ReadOnlyMemory<char> text, WordRunFormat value, string? id)
    {
        if (bufferedFont != value || bufferedStyle != id)
        {
            await FlushAsync().ConfigureAwait(false);
            bufferedFont = value;
            bufferedStyle = id;
        }
        while (text.Length != 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(buffer.Length == 4096 ? 1 : 4096 - buffer.Length, text.Length);
            buffer.Append(text.Span[..count]);
            text = text[count..];
            if (buffer.Length >= 4096 && !char.IsHighSurrogate(buffer[^1])) { await FlushAsync().ConfigureAwait(false); }
        }
    }

    private async Task FlushAsync()
    {
        if (buffer.Length == 0 || bufferedFont is null) { return; }
        await DocxWriter.Start(writer, "r").ConfigureAwait(false);
        await DocxWriter.WriteRunPropertiesAsync(writer, bufferedFont, bufferedStyle).ConfigureAwait(false);
        await DocxWriter.Start(writer, "t").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
        await writer.WriteStringAsync(buffer.ToString()).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        buffer.Clear();
    }

    public async Task FinishAsync()
    {
        pendingSpace = null;
        await FlushAsync().ConfigureAwait(false);
    }

    public void Dispose() => reservation.Dispose();
    private WordRunFormat EffectiveFont => (style is null ? paragraphDefault : textDefault).Overlay(font);
}
