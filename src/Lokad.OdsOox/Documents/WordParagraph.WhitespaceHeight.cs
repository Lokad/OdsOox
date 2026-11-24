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
    // Compare through each sequence separated by ordinary authored breaks.
    // A soft wrap can move whitespace or change the preceding script.
    private struct WhitespaceLineHeight(WordRunFormat baseline, bool otherMetrics)
    {
        private const string Blanks = " \t\u2002\u2003\u2005\u3000";
        private static readonly SearchValues<char> AffectedCharacters = SearchValues.Create(Blanks);

        private readonly WordRunFormat? font = baseline;
        private readonly bool paragraphHasOtherMetrics = otherMetrics;
        private bool hasWhitespace;
        private bool hasParagraphWhitespace;
        private bool hasInlineMetrics;
        private bool hasOtherMetrics = otherMetrics;
        public readonly bool Unqualified => hasWhitespace && hasOtherMetrics || hasParagraphWhitespace && hasInlineMetrics;

        public void ObserveText(ReadOnlySpan<char> text, WordRunFormat format)
        {
            if (font is null || Unqualified) { return; }
            if (text.ContainsAny(AffectedCharacters)) { ObserveWhitespace(); }
            if (hasOtherMetrics) { return; }
            ObserveFont(format);
            hasOtherMetrics = hasOtherMetrics || !IsLatinLineText(text);
        }

        public void ObserveToken(WordRunFormat format, bool tab, bool authoredBreak)
        {
            if (font is null || Unqualified) { return; }
            if (tab) { ObserveWhitespace(); }
            var differentMetrics = DifferentMetrics(font, format);
            hasOtherMetrics |= differentMetrics;
            if (authoredBreak && !differentMetrics && !Unqualified)
            {
                hasWhitespace = false;
                hasOtherMetrics = paragraphHasOtherMetrics;
            }
        }

        public void ObserveInlineMetrics()
        {
            // Inline objects can change the measured line floor under this policy.
            if (font is not null) { hasInlineMetrics = true; }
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
            { hasOtherMetrics = DifferentMetrics(font, format); }
        }

        private void ObserveWhitespace() { hasWhitespace = hasParagraphWhitespace = true; }

        private static bool DifferentMetrics(WordRunFormat baseline, WordRunFormat format) =>
            format.Hidden == true || format.Position is not null || format.SmallCaps == true
                || format.Emphasis is not (null or WordEmphasis.None) || !SameMetrics(baseline, format);
    }
}
