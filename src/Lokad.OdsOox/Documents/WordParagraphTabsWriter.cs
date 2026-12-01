using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal static class WordParagraphTabsWriter
{
    private const int MaximumStops = 64;
    private const int MaximumPosition = 31680;

    public static async Task WriteAsync(XmlWriter writer, WordParagraphFormat format, WordParagraphFormat? nativeBase,
        WordListParagraph? list, bool relative, bool reportLayout, ConversionContext context)
    {
        var current = format.Tabs; var numbered = list?.Layout.Tab;
        var inherited = current is null ? null : nativeBase?.Tabs;
        var realIndent = list?.IndentTab;
        if ((current?.Count ?? 0) == 0 && (inherited?.Count ?? 0) == 0 && numbered is null && realIndent is null) { return; }
        var leading = format.LeadingIndent(list, false, context);
        var sourceLeading = list?.SourceTabIndent is not null ? format.LeadingIndent(list, true, context) : leading;
        var nativeLeading = inherited is { Count: > 0 } && nativeBase is not null ? nativeBase.LeadingIndent(null, false, context) : 0;
        var indentStop = realIndent ?? ((current?.Count ?? 0) != 0 && (format.FirstLine ?? list?.Layout.FirstLine ?? 0) < 0 ? leading : (int?)null);
        var sourceIndex = 0; var inheritedIndex = 0; var count = 0;
        await Start(writer, "tabs").ConfigureAwait(false);
        while (sourceIndex < (current?.Count ?? 0) || inheritedIndex < (inherited?.Count ?? 0) || numbered is not null || indentStop is not null)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            long source = current is not null && sourceIndex < current.Count ? Position(current[sourceIndex], sourceLeading) : long.MaxValue;
            long previous = inherited is not null && inheritedIndex < inherited.Count ? Position(inherited[inheritedIndex], nativeLeading) : long.MaxValue;
            var position = Math.Min(Math.Min(source, previous), Math.Min(numbered ?? long.MaxValue, indentStop ?? long.MaxValue));
            if (position == source && current is not null)
            {
                var stop = current[sourceIndex++];
                if (reportLayout && numbered == position && (stop.Alignment != (format.Direction == ParagraphDirection.RightToLeft ? "right" : "left") || stop.Leader != "none"))
                { context.Unsupported("A differently aligned custom stop shares the list tab position; the custom stop is retained."); }
                var alignment = numbered == position && stop.Alignment == (format.Direction == ParagraphDirection.RightToLeft ? "right" : "left") && stop.Leader == "none" ? "num" : stop.Alignment;
                await Tab(alignment, position, stop.Leader).ConfigureAwait(false);
            }
            else if (numbered == position || realIndent == position) { await Tab("num", position, "none").ConfigureAwait(false); }
            else { await Tab("clear", position, "none").ConfigureAwait(false); }
            if (previous == position) { inheritedIndex++; }
            if (numbered == position) { numbered = null; }
            if (indentStop == position) { indentStop = null; }
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        long Position(WordTabStop tab, int leadingIndent) => (long)tab.Position + (relative ? leadingIndent : 0);

        async Task Tab(string alignment, long position, string leader)
        {
            // Word counts every tab record, including clears, before applying style inheritance.
            if (++count > MaximumStops)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A Word tab-stop set exceeds 64 records, including inherited clears."); }
            if (position is < -MaximumPosition or > MaximumPosition)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The resolved tab-stop position exceeds Word's range of minus to plus 22 inches."); }
            await Start(writer, "tab").ConfigureAwait(false);
            await Attribute(writer, "val", alignment).ConfigureAwait(false);
            await Attribute(writer, "pos", position.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
            if (leader != "none") { await Attribute(writer, "leader", leader).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }
}
