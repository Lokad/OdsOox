using System.Buffers;

namespace Lokad.OdsOox;

internal sealed partial class WordParagraph
{
    private WhitespaceLineHeight whitespaceLineHeight;

    public bool HasUnqualifiedWhitespaceLineHeight => whitespaceLineHeight.Unqualified;

    public void TrackWhitespaceLineHeight(WordRunFormat baseline, WordRunFormat? mark, bool otherMetrics)
    {
        whitespaceLineHeight = new(baseline, otherMetrics || mark is not null && !SameMetrics(baseline, baseline.Overlay(mark)));
    }

    private static bool SameMetrics(WordRunFormat left, WordRunFormat right) =>
        SameLineFace(left, right) && SameLineSize(left, right) && left.Emphasis == right.Emphasis;

    private static bool IsLatinLineText(ReadOnlySpan<char> text)
    {
        if (!text.ContainsAnyExceptInRange(' ', '~')) { return true; }
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is '\t' or ' ' or '\u2002' or '\u2003' or '\u2005' or '\u00A0') { continue; }
            if (OdfTextScript.Classify(rune) != TextScript.Latin) { return false; }
        }
        return true;
    }

    // Writer can skip whitespace portions on mixed lines. If all runs use the
    // same line metrics, taking their maximum is independent of that choice.
    // Compare with the paragraph's metrics over the whole paragraph because a
    // soft wrap can move the whitespace or change the preceding script.
    private struct WhitespaceLineHeight(WordRunFormat baseline, bool otherMetrics)
    {
        private const string Blanks = " \t\u2002\u2003\u2005\u3000";
        private static readonly SearchValues<char> AffectedCharacters = SearchValues.Create(Blanks);

        private readonly WordRunFormat? font = baseline;
        private bool hasWhitespace;
        private bool hasOtherMetrics = otherMetrics;
        public readonly bool Unqualified => hasWhitespace && hasOtherMetrics;

        public void ObserveText(ReadOnlySpan<char> text, WordRunFormat format)
        {
            if (font is null || Unqualified) { return; }
            hasWhitespace = hasWhitespace || text.ContainsAny(AffectedCharacters);
            if (hasOtherMetrics) { return; }
            ObserveFont(format);
            hasOtherMetrics = hasOtherMetrics || !IsLatinLineText(text);
        }

        public void ObserveToken(WordRunFormat format, bool tab)
        {
            if (font is null || Unqualified) { return; }
            hasWhitespace |= tab;
            ObserveFont(format);
        }

        public void ObserveOtherMetrics()
        {
            if (font is not null) { hasOtherMetrics = true; }
        }

        public void ObserveOpaqueContent()
        {
            if (font is null) { return; }
            hasWhitespace = true;
            hasOtherMetrics = true;
        }

        private void ObserveFont(WordRunFormat format)
        {
            if (!hasOtherMetrics && font is not null)
            {
                hasOtherMetrics = format.Hidden == true || format.Position is not null || format.SmallCaps == true
                    || format.Emphasis is not (null or WordEmphasis.None) || !SameMetrics(font, format);
            }
        }
    }
}
