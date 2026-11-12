using System.Text;

namespace Lokad.OdsOox;

internal sealed class CellTextBuilder(RowBuffer row, ConversionContext context)
{
    private static readonly FontPatch EmptyFont = new();
    private readonly StringBuilder text = new();
    private readonly List<TextRun> runs = [];
    private readonly List<(int Depth, FontPatch Previous)> frames = [];
    private FontPatch font = EmptyFont;
    private FontPatch? pendingSpace;
    private bool paragraphContent;
    public int Length => text.Length;
    public bool HasFormatting => runs.Any(r => r.Font != EmptyFont);

    public void BeginParagraph() { pendingSpace = null; paragraphContent = false; }
    public void EndParagraph() => pendingSpace = null;

    public void AppendCharacters(ReadOnlySpan<char> value)
    {
        // ODF 1.3, 6.1.2: raw XML whitespace collapses across transparent spans.
        // Explicit whitespace elements remain tokens until after this step, so they
        // neither collapse with neighboring raw spaces nor disappear at paragraph edges.
        var start = 0;
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] is not (' ' or '\t' or '\r' or '\n')) { continue; }
            Append(value[start..index]);
            if (paragraphContent && pendingSpace is null) { pendingSpace = font; }
            start = index + 1;
        }
        Append(value[start..]);
    }

    public void Enter(int depth, FontPatch patch)
    {
        if (frames.Count == frames.Capacity)
        {
            var capacity = frames.Capacity == 0 ? 4 : checked(frames.Capacity * 2);
            row.AdmitTextScratch(capacity, runs.Capacity);
            frames.Capacity = capacity;
        }
        frames.Add((depth, font));
        font = font.Overlay(patch);
    }

    public void Exit(int depth)
    {
        if (frames.Count != 0 && frames[^1].Depth == depth)
        {
            font = frames[^1].Previous;
            frames.RemoveAt(frames.Count - 1);
        }
    }

    public void Append(ReadOnlySpan<char> value)
    {
        if (value.Length == 0) { return; }
        FlushSpace();
        CheckLength(value.Length);
        AddRun(value.Length, font);
        text.Append(value);
        paragraphContent = true;
    }

    public void Spaces(int count)
    {
        FlushSpace();
        CheckLength(count);
        AddRun(count, font);
        text.Append(' ', count);
        paragraphContent = true;
    }

    public bool EqualsValue(string value) => text.Equals(value.AsSpan());
    public string RetainText() => row.RetainText(text);
    public IReadOnlyList<TextRun> RetainRuns() => HasFormatting ? row.RetainRuns(runs) : [];

    private void FlushSpace()
    {
        if (pendingSpace is not { } spaceFont) { return; }
        CheckLength(1);
        AddRun(1, spaceFont);
        text.Append(' ');
        pendingSpace = null;
    }

    private void AddRun(int length, FontPatch runFont)
    {
        if (runs.Count != 0 && runs[^1].Font == runFont)
        {
            runs[^1] = runs[^1] with { Length = runs[^1].Length + length };
            return;
        }
        if (runs.Count == runs.Capacity)
        {
            var capacity = runs.Capacity == 0 ? 4 : checked(runs.Capacity * 2);
            row.AdmitTextScratch(frames.Capacity, capacity);
            runs.Capacity = capacity;
        }
        runs.Add(new(text.Length, length, runFont));
    }

    private void CheckLength(int count)
    {
        if (count > 32767 - text.Length)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The string exceeds the XLSX cell text bound.");
        }
    }
}
