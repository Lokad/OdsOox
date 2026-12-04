using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class DocumentRevisions
{
    private string? firstMoveCandidate;
    private string? secondMoveCandidate;
    private bool additionalMoveMetadata;
    private ParagraphMove? paragraphMove;

    public bool HasMoveCandidates => firstMoveCandidate is not null && secondMoveCandidate is not null && !additionalMoveMetadata;

    private void ObserveMoveMetadata(string region)
    {
        if (firstMoveCandidate is null) { firstMoveCandidate = region; }
        else if (secondMoveCandidate is null && firstMoveCandidate != region) { secondMoveCandidate = region; }
        else { additionalMoveMetadata = true; }
    }

    private enum MovePhase { Seeking, Source, Destination, DestinationEnd, Complete }

    private sealed record MoveDefinition(string Name, uint Id, string Author, string Date, string? Style, string? Text);
    private sealed record ParagraphMove(string From, string To, XmlSourcePosition SourceParagraph, XmlSourcePosition DestinationParagraph);

    // Probe only documents with two explicit Writer move identifiers already seen in the
    // identity pass. The main reader still validates and diagnoses every source declaration.
    public async Task<bool> PlanParagraphMoveAsync(XmlPart xml)
    {
        using var scratch = context.Reserve(budget, 16 * 1024);
        var reader = xml.Reader;
        MoveDefinition? from = null, to = null;
        string? independentInsertion = null;
        var foundIndependentInsertion = false;
        while (await xml.ReadAsync().ConfigureAwait(false) && !(reader.Depth == 1 && xml.Is(OdfPackage.Office, "body"))) { }
        if (!await xml.ReadAsync().ConfigureAwait(false)) { return false; }
        while (reader.Depth == 2 && reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.Comment)
        { if (!await xml.ReadAsync().ConfigureAwait(false)) { return false; } }
        if (reader.Depth != 2 || !xml.Is(OdfPackage.Office, "text")) { return false; }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.Depth == 2 && reader.NodeType == XmlNodeType.EndElement) { break; }
            if (reader.Depth == 3 && xml.Is(OdfPackage.Text, "tracked-changes") && !reader.IsEmptyElement)
            {
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.Depth == 3 && reader.NodeType == XmlNodeType.EndElement) { break; }
                    if (reader.Depth != 4 || !xml.Is(OdfPackage.Text, "changed-region")) { continue; }
                    var authored = reader.GetAttribute("id", Xml) ?? reader.GetAttribute("id", OdfPackage.Text);
                    if (authored != firstMoveCandidate && authored != secondMoveCandidate)
                    {
                        if (!reader.IsEmptyElement && await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (reader.Depth == 5 && xml.Is(OdfPackage.Text, "insertion"))
                            {
                                independentInsertion = !foundIndependentInsertion && authored is not null ? aliases.GetValueOrDefault(authored).Name : null;
                                foundIndependentInsertion = true;
                            }
                            while (reader.Depth > 4 && await xml.ReadAsync().ConfigureAwait(false)) { }
                        }
                        continue;
                    }
                    var definition = await ReadMoveDefinitionAsync(xml, authored).ConfigureAwait(false);
                    if (definition is null) { return false; }
                    if (definition.Text is not null && from is null) { from = definition; }
                    else if (definition.Text is null && to is null) { to = definition; }
                    else { return false; }
                }
                break;
            }
        }
        if (from is null || to is null || from.Id != to.Id || from.Author != to.Author || from.Date != to.Date) { return false; }

        XmlSourcePosition? source = null;
        XmlSourcePosition destination = default;
        var phase = MovePhase.Seeking;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.Depth == 2 && reader.NodeType == XmlNodeType.EndElement) { break; }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            if (reader.Depth == 3 && (OdtShapeReader.IsDrawing(reader) || xml.Is(OdfPackage.Text, "page-sequence"))) { return false; }
            if (reader.Depth == 3 && xml.Is(OdfPackage.Text, "p") && !reader.IsEmptyElement && phase != MovePhase.Complete)
            {
                var paragraph = xml.ParagraphPosition;
                var styleMatches = MoveStyleMatches(xml, from.Style);
                if (!await xml.ReadAsync().ConfigureAwait(false)) { return false; }
                var deleted = IsMoveMarker("change", from.Name);
                var inserted = IsMoveMarker("change-start", to.Name);
                if (phase == MovePhase.Seeking && !deleted && !inserted)
                {
                    if (IsPairMarker()) { return false; }
                    continue;
                }
                if (!styleMatches) { return false; }
                switch (phase)
                {
                    case MovePhase.Seeking when deleted:
                    case MovePhase.Source:
                        var upward = phase == MovePhase.Source;
                        if (!deleted || OmittedDeletion(xml.Position) || !await ReadSurvivorAsync(upward).ConfigureAwait(false))
                        { return false; }
                        source = paragraph;
                        phase = upward ? MovePhase.Complete : MovePhase.Destination;
                        break;
                    case MovePhase.Seeking:
                    case MovePhase.Destination:
                        if (!inserted || await ReadMoveTextAsync(xml, 3, false).ConfigureAwait(false) != from.Text) { return false; }
                        destination = paragraph;
                        phase = MovePhase.DestinationEnd;
                        break;
                    case MovePhase.DestinationEnd:
                        if (!IsMoveMarker("change-end", to.Name)) { return false; }
                        if (source is null && await ReadMoveTextAsync(xml, 3, false).ConfigureAwait(false) is not { Length: > 0 })
                        { return false; }
                        phase = source is null ? MovePhase.Source : MovePhase.Complete;
                        break;
                }
            }
            else if (IsPairMarker() || phase is not (MovePhase.Seeking or MovePhase.Complete) && reader.Depth == 3) { return false; }
        }
        if (phase != MovePhase.Complete || source is not { } origin) { return false; }
        Admit(1024);
        paragraphMove = new(from.Name, to.Name, origin, destination);
        return true;

        // Writer may append one independently tracked insertion to the surviving
        // source paragraph. It starts after the deleted paragraph's join boundary.
        async Task<bool> ReadSurvivorAsync(bool upward)
        {
            var adjacent = upward ? independentInsertion : null;
            if (await ReadMoveTextAsync(xml, 3, adjacent is not null).ConfigureAwait(false) is not { Length: > 0 })
            { return false; }
            if (reader.NodeType == XmlNodeType.EndElement) { return true; }
            if (adjacent is null || !IsMoveMarker("change-start", adjacent)) { return false; }
            if (!await xml.ReadAsync().ConfigureAwait(false) || reader.Depth != 4 || reader.NodeType != XmlNodeType.Text) { return false; }
            do { if (!await xml.ReadAsync().ConfigureAwait(false)) { return false; } }
            while (reader.Depth == 4 && reader.NodeType == XmlNodeType.Text);
            return reader.Depth == 4 && IsMoveMarker("change-end", adjacent)
                && await xml.ReadAsync().ConfigureAwait(false) && reader.Depth == 3 && reader.NodeType == XmlNodeType.EndElement;
        }

        string? MarkerName()
        {
            var id = reader.GetAttribute("change-id", OdfPackage.Text);
            return id is null ? null : aliases.GetValueOrDefault(id).Name;
        }

        bool IsMoveMarker(string kind, string name) => xml.Is(OdfPackage.Text, kind) && reader.IsEmptyElement
            && xml.FirstUnsupportedAttribute((OdfPackage.Text, "change-id")) is null && MarkerName() == name;

        bool IsPairMarker() => reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == OdfPackage.Text
            && reader.LocalName is "change" or "change-start" or "change-end"
            && (MarkerName() == from.Name || MarkerName() == to.Name);
    }

    private static async Task<MoveDefinition?> ReadMoveDefinitionAsync(XmlPart xml, string? name)
    {
        var reader = xml.Reader;
        if (name is null || reader.IsEmptyElement || xml.FirstUnsupportedAttribute((Xml, "id"), (OdfPackage.Text, "id")) is not null
            || !await xml.ReadAsync().ConfigureAwait(false) || reader.Depth != 5 || reader.IsEmptyElement) { return null; }
        var deletion = xml.Is(OdfPackage.Text, "deletion");
        if ((!deletion && !xml.Is(OdfPackage.Text, "insertion")) || xml.FirstUnsupportedAttribute() is not null
            || !await xml.ReadAsync().ConfigureAwait(false) || !xml.Is(OdfPackage.Office, "change-info")
            || reader.Depth != 6 || reader.IsEmptyElement || xml.FirstUnsupportedAttribute() is not null) { return null; }

        string? author = null, date = null, style = null, text = null;
        uint id = 0;
        while (await xml.ReadAsync().ConfigureAwait(false) && !AtEnd(6))
        {
            if (reader.Depth != 7 || reader.IsEmptyElement || xml.FirstUnsupportedAttribute() is not null) { return null; }
            if (xml.Is(DocumentAttribution.Dc, "creator") && author is null)
            { if ((author = await ReadMoveTextAsync(xml, 7, false).ConfigureAwait(false)) is null || author.Length > 255) { return null; } }
            else if (xml.Is(DocumentAttribution.Dc, "date") && date is null)
            { if ((date = await ReadMoveTextAsync(xml, 7, false).ConfigureAwait(false)) is null || date.Length > 64) { return null; } }
            else if (xml.Is(WriterExtension, "move-id") && id == 0)
            {
                var value = await ReadMoveTextAsync(xml, 7, false).ConfigureAwait(false);
                if (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id < 2) { return null; }
            }
            else { return null; }
        }
        if (author is null || date is null || id == 0 || !await xml.ReadAsync().ConfigureAwait(false)) { return null; }
        if (deletion)
        {
            if (reader.Depth != 6 || !xml.Is(OdfPackage.Text, "p") || reader.IsEmptyElement) { return null; }
            style = reader.GetAttribute("style-name", OdfPackage.Text);
            if (!MoveStyleMatches(xml, style)) { return null; }
            text = await ReadMoveTextAsync(xml, 6, false).ConfigureAwait(false);
            if (text is not { Length: > 0 } || !await xml.ReadAsync().ConfigureAwait(false)
                || reader.Depth != 6 || !xml.Is(OdfPackage.Text, "p") || !reader.IsEmptyElement || !MoveStyleMatches(xml, style)
                || !await xml.ReadAsync().ConfigureAwait(false)) { return null; }
        }
        if (!AtEnd(5) || !await xml.ReadAsync().ConfigureAwait(false) || !AtEnd(4)) { return null; }
        return new(name, id, author, date, style, text);

        bool AtEnd(int depth) => reader.Depth == depth && reader.NodeType == XmlNodeType.EndElement;
    }

    private static bool MoveStyleMatches(XmlPart xml, string? style)
        => style is null or "Standard" && xml.Reader.GetAttribute("style-name", OdfPackage.Text) == style
            && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null;

    // This profile is deliberately one nonempty plain paragraph, with no ambiguity from
    // repeated spaces, inline objects, style changes or multi-script run splitting.
    private static async Task<string?> ReadMoveTextAsync(XmlPart xml, int depth, bool stopAtInsertion)
    {
        var text = new StringBuilder();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.Depth == depth && reader.NodeType == XmlNodeType.EndElement) { return text.ToString(); }
            if (reader.Depth != depth + 1) { return null; }
            if (stopAtInsertion && xml.Is(OdfPackage.Text, "change-start")) { return text.ToString(); }
            if (reader.NodeType != XmlNodeType.Text) { return null; }
            int size;
            while ((size = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
            {
                if (size > 512 - text.Length) { return null; }
                foreach (var character in xml.TextChunk(size))
                {
                    if (character < ' ' || character > '~' || character == ' ' && (text.Length == 0 || text[^1] == ' ')) { return null; }
                    text.Append(character);
                }
            }
            if (text.Length != 0 && text[^1] == ' ') { return null; }
        }
        return null;
    }

    private bool IsMoved(string name) => paragraphMove is { } move && (name == move.From || name == move.To);

    public WordRevision? MoveFromFence(XmlSourcePosition position)
        => paragraphMove is { } move && move.SourceParagraph == position ? Next(definitions[move.From]) : null;

    public WordRevision? MoveToFence(XmlSourcePosition position)
        => paragraphMove is { } move && move.DestinationParagraph == position ? Next(definitions[move.To]) : null;
}
