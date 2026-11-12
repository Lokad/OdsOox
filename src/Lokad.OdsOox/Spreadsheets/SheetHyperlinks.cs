using System.Text;

namespace Lokad.OdsOox;

internal readonly record struct HyperlinkSpec(string? Target, string? Location, string? Tooltip, string? Display);
internal readonly record struct HyperlinkRange(int FirstColumn, int LastColumn, int FirstRow, int LastRow, int Link);

internal sealed class SheetHyperlinks(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly List<HyperlinkSpec> links = [];
    private readonly Dictionary<HyperlinkSpec, int> linkIds = [];
    private readonly List<string> targets = [];
    private readonly Dictionary<string, int> targetIds = new(StringComparer.Ordinal);
    private readonly List<HyperlinkRange> ranges = [];
    private readonly Dictionary<(int First, int Last, int Link), int> lastRanges = [];
    private IMemoryReservation? reservation;
    private long characters;
    public IReadOnlyList<HyperlinkRange> Ranges => ranges;
    public IReadOnlyList<string> Targets => targets;
    public HyperlinkSpec Link(int index) => links[index];
    public int TargetId(string target) => targetIds[target];

    public void Add(RowBuffer row, int firstRow, int repeat)
    {
        foreach (var cell in row.Cells)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (cell.Hyperlink is not { } link) { continue; }
            if (!linkIds.TryGetValue(link, out var id))
            {
                // Admit this sheet's retained strings before the row owner expires.
                characters = checked(characters + (link.Location?.Length ?? 0) + (link.Tooltip?.Length ?? 0) + (link.Display?.Length ?? 0));
                if (link.Target is { } target && !targetIds.ContainsKey(target)) { characters = checked(characters + target.Length); }
                Admit();
                if (link.Target is { } external)
                {
                    if (!targetIds.TryGetValue(external, out var targetId))
                    {
                        targets.Add(external); targetId = targets.Count; targetIds.Add(external, targetId);
                    }
                    link = link with { Target = targets[targetId - 1] };
                }
                id = links.Count; links.Add(link); linkIds.Add(link, id);
            }
            var key = (cell.Column, cell.Column + cell.Repeat - 1, id);
            if (lastRanges.TryGetValue(key, out var previous) && ranges[previous].LastRow + 1 == firstRow)
            {
                ranges[previous] = ranges[previous] with { LastRow = firstRow + repeat - 1 };
                continue;
            }
            if (ranges.Count >= 65_530)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The sheet exceeds the supported 65,530 native hyperlink objects.");
            }
            Admit();
            lastRanges[key] = ranges.Count;
            ranges.Add(new(key.Item1, key.Item2, firstRow, firstRow + repeat - 1, id));
        }
    }

    private void Admit()
    {
        // Coarse table capacity/growth overlap, target identity indexes and retained strings.
        var required = checked(8192 + characters * 4L + (links.Count + targets.Count + ranges.Count + 3) * 512L);
        var bytes = checked((required + 65535) / 65536 * 65536);
        if (reservation is null) { reservation = context.Reserve(budget, bytes); }
        else { context.Grow(reservation, bytes); }
    }

    public static HyperlinkSpec? Read(XmlPart xml, RowBuffer row, ConversionContext context)
    {
        const string xlink = "http://www.w3.org/1999/xlink";
        var href = xml.Reader.GetAttribute("href", xlink);
        if (href is null) { context.Invalid("A hyperlink requires a target IRI."); }
        var tooltip = xml.Reader.GetAttribute("title", OdfPackage.Office);
        row.AdmitHyperlinkScratch(checked(href.Length * 4L + (tooltip?.Length ?? 0) + 64));
        if (xml.Reader.GetAttribute("type", xlink) is not (null or "simple")
            || xml.Reader.GetAttribute("actuate", xlink) is not (null or "onRequest"))
        {
            context.Unsupported("Only simple, on-request hyperlinks have a native cell mapping.");
            return null;
        }
        if (href.Length == 0) { context.Unsupported("An empty self-document hyperlink target has no implemented mapping."); return null; }
        if (href.Any(c => c < ' ')) { context.Invalid("A hyperlink IRI contains a control character."); }
        for (var index = 0; index < href.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (href[index] != '%') { continue; }
            if (index + 2 >= href.Length || !char.IsAsciiHexDigit(href[index + 1]) || !char.IsAsciiHexDigit(href[index + 2])) { context.Invalid("A hyperlink IRI contains an invalid percent escape."); }
            index += 2;
        }
        if (href[0] == '#')
        {
            var fragment = Uri.UnescapeDataString(href[1..]);
            if (OpenFormula.IsName(fragment)) { return new(null, fragment, tooltip, null); }
            if (TryLocation(fragment, out var location)) { return new(null, location, tooltip, null); }
            context.Unsupported("This internal hyperlink fragment is not a supported cell/range address or defined name.");
            return null;
        }
        if (!Uri.TryCreate(href, UriKind.RelativeOrAbsolute, out var uri))
        {
            context.Unsupported("This external IRI has no mapping in the framework URI profile."); return null;
        }
        if (uri.IsAbsoluteUri || href[0] == '/') { return new(href, null, tooltip, null); }
        // ODF 1.3 part 2, 3.7: from root content.xml the first leading ../ exits
        // the package. XLSX external relationships already use the package's base.
        // This is lexical URI resolution, never a filesystem/network lookup.
        var end = href.AsSpan().IndexOfAny('?', '#');
        if (end < 0) { end = href.Length; }
        var start = 0;
        while (href.AsSpan(start, end - start).StartsWith("./")) { start += 2; }
        if (href.AsSpan(start, end - start).StartsWith("../")) { return new("./" + href[(start + 3)..], null, tooltip, null); }
        if (href.AsSpan(start, end - start).SequenceEqual("..")) { return new("." + href[end..], null, tooltip, null); }
        context.Unsupported("A hyperlink into the source package or a self-document query has no implemented member mapping; its target is omitted.");
        return null;
    }

    private static bool TryLocation(string source, out string location)
    {
        location = "";
        var position = 0;
        if (!Sheet(source, ref position, out var sheet)) { return false; }
        var prefix = sheet.Length == 0 ? "" : "'" + sheet.Replace("'", "''", StringComparison.Ordinal) + "'!";
        if (sheet.Length != 0 && OpenFormula.IsName(source[position..])) { location = prefix + source[position..]; return true; }
        var first = Address(source, ref position);
        if (first is null) { return false; }
        var last = first;
        var range = position < source.Length && source[position] == ':';
        if (range)
        {
            position++;
            if (!Sheet(source, ref position, out var endSheet)
                || endSheet.Length != 0 && !endSheet.Equals(sheet, StringComparison.OrdinalIgnoreCase)) { return false; }
            last = Address(source, ref position);
        }
        if (last is null || first.Value.Shape != last.Value.Shape || !range && first.Value.Shape != 0 || position != source.Length) { return false; }
        location = prefix + first.Value.Text + (range ? ":" + last.Value.Text : "");
        return true;
    }

    private static bool Sheet(string source, ref int position, out string sheet)
    {
        var start = position;
        if (position < source.Length && source[position] == '$') { position++; }
        sheet = "";
        if (position < source.Length && source[position] == '\'')
        {
            var text = new StringBuilder(); position++;
            var closed = false;
            while (position < source.Length)
            {
                var c = source[position++];
                if (c != '\'') { text.Append(c); continue; }
                if (position < source.Length && source[position] == '\'') { text.Append('\''); position++; continue; }
                closed = true; break;
            }
            if (!closed || position >= source.Length || source[position++] != '.') { return false; }
            sheet = text.ToString();
        }
        else
        {
            var dot = source.IndexOf('.', position);
            var colon = source.IndexOf(':', position);
            if (dot >= 0 && (colon < 0 || dot < colon)) { sheet = source[position..dot]; position = dot + 1; }
            else { position = start; }
        }
        if (sheet.Length > 31 || sheet.AsSpan().IndexOfAny("[]:*?/\\") >= 0 || sheet.Any(c => c < ' ')
            || sheet.Length != 0 && (sheet[0] == '\'' || sheet[^1] == '\'')) { return false; }
        return true;
    }

    private static (string Text, int Shape)? Address(string text, ref int position)
    {
        var start = position;
        if (position < text.Length && text[position] == '$') { position++; }
        var columns = position;
        var column = 0;
        while (position < text.Length && text[position] is >= 'A' and <= 'Z')
        {
            if (column > 16_384) { return null; }
            column = column * 26 + text[position++] - 'A' + 1;
        }
        var hasColumn = position != columns;
        if (hasColumn && position < text.Length && text[position] == '$') { position++; }
        var rows = position;
        var row = 0;
        while (position < text.Length && char.IsAsciiDigit(text[position]))
        {
            if (row > 1_048_576) { return null; }
            row = row * 10 + text[position++] - '0';
        }
        var hasRow = position != rows;
        if (!hasColumn && !hasRow || hasRow && text[rows] == '0' || row > 1_048_576 || column > 16_384) { return null; }
        return (text[start..position], hasColumn ? hasRow ? 0 : 1 : 2);
    }

    public void Dispose() => reservation?.Dispose();
}
