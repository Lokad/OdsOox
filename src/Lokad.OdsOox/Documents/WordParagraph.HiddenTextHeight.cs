using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class WordParagraph
{
    private HiddenTextLineHeight hiddenTextLineHeight;

    public bool HasUnqualifiedHiddenTextLineHeight => hiddenTextLineHeight.Unqualified;

    public void TrackHiddenTextLineHeight(bool ignore, WordRunFormat baseline, WordRunFormat? mark, bool specialLineMetrics)
    {
        var effectiveMark = mark is null ? baseline : baseline.Overlay(mark);
        var ordinaryMark = effectiveMark.Hidden != true && SameMetrics(baseline, effectiveMark);
        hiddenTextLineHeight = new(baseline, ignore, specialLineMetrics || baseline.Hidden == true, ordinaryMark);
    }

    private struct HiddenTextLineHeight(WordRunFormat? baseline, bool ignore, bool specialLineMetrics, bool ordinaryMark)
    {
        private readonly WordRunFormat? font = baseline;
        private Line line;
        private bool hasVisibleContent;
        private bool hasUnqualifiedLine;
        private bool previousBreakDiffers;
        private bool hasHiddenText;

        public readonly bool HasHiddenText => hasHiddenText;

        // Writer can remove a paragraph consisting entirely of hidden text from
        // layout, even when its authored paragraph mark has ordinary formatting.
        public readonly bool Unqualified => HasHiddenText &&
            (!hasVisibleContent || specialLineMetrics || hasUnqualifiedLine || NeedsWarning(ordinaryMark));

        public readonly HiddenTextLineHeight ForNestedContent() => new(font, ignore, specialLineMetrics, ordinaryMark);

        public void ObserveText(ReadOnlySpan<char> text, WordRunFormat format, bool combined)
        {
            if (font is null || hasUnqualifiedLine) { return; }
            if (combined) { ObserveOpaqueContent(format.Hidden == true); return; }
            if (format.Hidden == true)
            {
                ObserveHidden(format, IsLatinLineText(text));
                return;
            }

            if (ignore && line.HasVisibleGlyph) { return; }
            if (text.ContainsAnyInRange('!', '~')) { ObserveVisibleGlyph(format, ignore || IsLatinLineText(text)); return; }
            var hasSpace = false;
            foreach (var rune in text.EnumerateRunes())
            {
                if (Rune.IsWhiteSpace(rune)) { hasSpace = true; }
                else if (Rune.IsLetterOrDigit(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune))
                { ObserveVisibleGlyph(format, ignore || IsLatinLineText(text)); return; }
            }
            if (hasSpace) { ObserveSpace(format, IsLatinLineText(text)); }
        }

        public void ObserveToken(WordRunFormat format, bool lineBreak)
        {
            if (font is null || hasUnqualifiedLine) { return; }
            // Hidden line breaks and tabs are part of the hidden span. Word and
            // Writer suppress their advance along with the other hidden text.
            if (format.Hidden == true) { ObserveHidden(format, true); return; }
            if (!lineBreak) { ObserveSpace(format, true); return; }

            hasVisibleContent = true;
            var ordinaryBreak = SameMetrics(font, format);
            hasUnqualifiedLine = NeedsWarning(ordinaryBreak);
            previousBreakDiffers = !ordinaryBreak;
            line = default;
        }

        public void ObserveOpaqueContent(bool hidden)
        {
            if (font is null || hasUnqualifiedLine) { return; }
            hasHiddenText |= hidden;
            line.HasHidden |= hidden;
            line.Opaque = true;
        }

        private void ObserveVisibleGlyph(WordRunFormat format, bool latin)
        {
            hasVisibleContent = true;
            line.HasVisibleGlyph = true;
            if (!ignore && font is not null)
            { line.VisibleMayBeSmaller |= !SameOrdinaryTypeface(format, latin) || !AtLeastAsLarge(format, font); }
        }

        private void ObserveSpace(WordRunFormat format, bool latin)
        {
            if (font is null) { return; }
            hasVisibleContent = true;
            line.HasSpace = true;
            line.StyledSpace |= !SameOrdinaryTypeface(format, latin) || !SameLineSize(font, format);
        }

        private void ObserveHidden(WordRunFormat format, bool latin)
        {
            if (font is null) { return; }
            hasHiddenText = true;
            line.HasHidden = true;
            var sameTypeface = SameOrdinaryTypeface(format, latin);
            line.HiddenDiffers |= !sameTypeface || !SameLineSize(font, format);
            line.HiddenMayBeLarger |= !sameTypeface || !AtLeastAsLarge(font, format);
        }

        private readonly bool SameOrdinaryTypeface(WordRunFormat format, bool latin) => font is not null && latin
            && format.Position is null && format.SmallCaps != true && format.Emphasis is null or WordEmphasis.None
            && SameLineTypeface(font, format);

        private readonly bool NeedsWarning(bool ordinaryTerminator)
        {
            if (!line.HasHidden) { return false; }
            if (line.Opaque) { return true; }
            if (line.HasVisibleGlyph)
            {
                // A hidden portion has no width. With the setting enabled it
                // contributes no height on a line containing ordinary glyphs.
                return !ignore && (line.HiddenMayBeLarger || line.VisibleMayBeSmaller || line.StyledSpace);
            }
            if (!ordinaryTerminator || previousBreakDiffers || line.StyledSpace) { return true; }
            return line.HiddenDiffers && !(ignore && line.HasSpace);
        }

        private struct Line
        {
            public bool HasHidden;
            public bool HasVisibleGlyph;
            public bool HasSpace;
            public bool StyledSpace;
            public bool Opaque;
            public bool HiddenDiffers;
            public bool HiddenMayBeLarger;
            public bool VisibleMayBeSmaller;
        }
    }
}
