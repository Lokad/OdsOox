using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed class CellTextBuilder(RowBuffer row, ConversionContext context, int maximumLength)
{
    private static readonly FontPatch EmptyFont = FontPatch.Empty;
    private readonly StringBuilder text = new();
    private readonly List<TextRun> runs = [];
    private readonly List<(int Depth, FontPatch Previous, HyperlinkSpec? Link, int LinkStart)> frames = [];
    private FontPatch font = EmptyFont;
    private FontPatch? pendingSpace;
    private bool paragraphContent;
    private bool trackCalcSpaces;
    private int bareSpaces;
    private HyperlinkSpec? link;
    private HyperlinkSpec? pendingLink;
    private HyperlinkSpec? firstLink;
    private int linkedCharacters;
    private int? linkDepth;
    public int Length => text.Length;
    public int MaximumLength => maximumLength;
    public bool HasFormatting => runs.Any(r => r.Font != EmptyFont);
    public bool IsPlain => firstLink is null && !HasFormatting;

    public void BeginParagraph() => BeginParagraph(trackCalcSpaces: false);

    public void BeginParagraph(bool trackCalcSpaces)
    {
        pendingSpace = null;
        paragraphContent = false;
        this.trackCalcSpaces = trackCalcSpaces;
        bareSpaces = 0;
    }

    public void StopTrackingCalcSpaces() => trackCalcSpaces = false;

    public (int BareSpaces, bool TerminalSpace) EndParagraph()
    {
        var terminalSpace = trackCalcSpaces && paragraphContent && bareSpaces == 0 && pendingSpace is not null
            && !char.IsWhiteSpace(text[^1]) && char.GetUnicodeCategory(text[^1]) is not (UnicodeCategory.Control or UnicodeCategory.Format);
        pendingSpace = null;
        return (trackCalcSpaces && !paragraphContent ? bareSpaces : 0, terminalSpace);
    }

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
            if (trackCalcSpaces)
            {
                // The plain-text case permits one ASCII space per run after text.
                if (value[index] != ' ' || paragraphContent && (bareSpaces != 0 || pendingSpace is not null))
                { trackCalcSpaces = false; }
                else if (!paragraphContent && bareSpaces <= maximumLength) { bareSpaces++; }
            }
            if (paragraphContent && pendingSpace is null) { pendingSpace = font; pendingLink = link; }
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
        frames.Add((depth, font, link, -1));
        font = font.Overlay(patch);
    }

    public void EnterLink(int depth, FontPatch patch, HyperlinkSpec? target)
    {
        if (linkDepth is not null) { context.Invalid("Text hyperlinks cannot be nested."); }
        Enter(depth, patch);
        frames[^1] = frames[^1] with { LinkStart = text.Length };
        linkDepth = depth; link = target;
    }

    public void Exit(int depth)
    {
        if (frames.Count != 0 && frames[^1].Depth == depth)
        {
            if (linkDepth == depth)
            {
                if (link is not null && frames[^1].LinkStart == text.Length) { context.Unsupported("An empty hyperlink anchor has no native clickable cell span; its target is omitted."); }
                linkDepth = null;
            }
            font = frames[^1].Previous;
            link = frames[^1].Link;
            frames.RemoveAt(frames.Count - 1);
        }
    }

    public void Append(ReadOnlySpan<char> value)
    {
        if (value.Length == 0) { return; }
        FlushSpace();
        CheckLength(value.Length);
        AddRun(value.Length, font, link);
        text.Append(value);
        paragraphContent = true;
    }

    public void Spaces(int count)
    {
        FlushSpace();
        CheckLength(count);
        AddRun(count, font, link);
        if (count <= 32767) { text.Append(' ', count); }
        else
        {
            while (count != 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var chunk = Math.Min(count, 8192); text.Append(' ', chunk); count -= chunk;
            }
        }
        paragraphContent = true;
    }

    public bool EqualsValue(string value) => text.Equals(value.AsSpan());

    public bool EqualsFormattedValue(string value, NumberTextAffixes affixes)
    {
        if (text.Length != affixes.Prefix.Length + value.Length + affixes.Suffix.Length) { return false; }
        var position = 0;
        var section = affixes.Prefix.AsSpan();
        foreach (var chunk in text.GetChunks())
        {
            var remaining = chunk.Span;
            while (!remaining.IsEmpty)
            {
                while (section.IsEmpty)
                {
                    switch (position++)
                    {
                        case 0: section = value.AsSpan(); break;
                        case 1: section = affixes.Suffix.AsSpan(); break;
                        default: return false;
                    }
                }
                var count = Math.Min(remaining.Length, section.Length);
                if (!remaining[..count].SequenceEqual(section[..count])) { return false; }
                remaining = remaining[count..];
                section = section[count..];
            }
        }
        return true;
    }

    public string RetainText() => row.RetainText(text);
    public IReadOnlyList<TextRun> RetainRuns() => HasFormatting ? row.RetainRuns(runs) : [];

    public HyperlinkSpec? ResolveLink(CellKind kind, string value)
    {
        if (firstLink is not { } target) { return null; }
        if (linkedCharacters != text.Length)
        {
            context.Unsupported("Partial-cell or multiple hyperlink targets cannot retain their text spans in XLSX; only the first target is retained for the whole cell.");
        }
        return kind == CellKind.String && EqualsValue(value) ? target : target with { Display = RetainText() };
    }

    private void FlushSpace()
    {
        if (pendingSpace is not { } spaceFont) { return; }
        CheckLength(1);
        AddRun(1, spaceFont, pendingLink);
        text.Append(' ');
        pendingSpace = null;
    }

    private void AddRun(int length, FontPatch runFont, HyperlinkSpec? runLink)
    {
        if (runLink is { } target)
        {
            if (firstLink is null)
            {
                row.Retain(checked((long)(target.Target?.Length ?? 0) + (target.Location?.Length ?? 0) + (target.Tooltip?.Length ?? 0)));
                firstLink = target;
            }
            if (firstLink == target) { linkedCharacters += length; }
        }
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
        if (count > maximumLength - text.Length)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                maximumLength == 32767 ? "The string exceeds the XLSX cell text bound." : "The drawing paragraph exceeds the managed string bound.");
        }
        row.AdmitTextBuffer(checked(text.Length + count));
    }
}
