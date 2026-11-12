using System.Text;

namespace Lokad.OdsOox;

internal sealed class CellTextBuilder(RowBuffer row, ConversionContext context)
{
    private static readonly FontPatch EmptyFont = new();
    private readonly StringBuilder text = new();
    private readonly List<TextRun> runs = [];
    private readonly List<(int Depth, FontPatch Previous)> frames = [];
    private FontPatch font = EmptyFont;
    public int Length => text.Length;
    public bool HasFormatting => runs.Any(r => r.Font != EmptyFont);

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
        CheckLength(value.Length);
        if (value.Length == 0) { return; }
        AddRun(value.Length);
        text.Append(value);
    }

    public void Spaces(int count)
    {
        CheckLength(count);
        AddRun(count);
        text.Append(' ', count);
    }

    public bool EqualsValue(string value) => text.Equals(value.AsSpan());
    public string RetainText() => row.RetainText(text);
    public IReadOnlyList<TextRun> RetainRuns() => HasFormatting ? row.RetainRuns(runs) : [];

    private void AddRun(int length)
    {
        if (runs.Count != 0 && runs[^1].Font == font)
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
        runs.Add(new(text.Length, length, font));
    }

    private void CheckLength(int count)
    {
        if (count > 32767 - text.Length)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The string exceeds the XLSX cell text bound.");
        }
    }
}
