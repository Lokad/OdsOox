using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record RevisionAnnotation(string Kind, string Author, string? Date);
public sealed record RevisionAtom(string Kind, string Text, IReadOnlyList<RevisionAnnotation> Changes);
public sealed record RevisionHistory(bool Tracking, IReadOnlyList<string> AcceptedParagraphs, IReadOnlyList<string> RejectedParagraphs,
    IReadOnlyList<RevisionAtom> Atoms, IReadOnlyList<string> Errors);

// Reconstructs both views from native content and paragraph-mark revisions. IDs identify
// native annotation records, while equivalent run splits do not change source intent.
public static class DocumentRevisionHistory
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string UnsupportedNumbering = "Rejected numbering requires surviving main-body paragraph marks without boundary synthesis or numbering revisions.";
    private sealed record RowRevision(int Table, int Row, RevisionAnnotation[] Changes);

    public static RevisionHistory Read(string path) => ReadMainStory(path, null, null);

    private static RevisionHistory ReadMainStory(string path, JsonElement? rowIntent, JsonElement? rejectedNumbering)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        return main is null ? new(false, [], [], [], errors) : Read(zip, main, main, errors, rowIntent, rejectedNumbering);
    }
    public static RevisionHistory Read(string path, string story)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        return main is null ? new(false, [], [], [], errors) : Read(zip, main, story, errors, null, null);
    }
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var found = ReadMainStory(path, intent.TryGetProperty("rowRevisions", out var rows) ? rows : null,
            intent.TryGetProperty("rejectedNumbering", out var numbering) ? numbering : null);
        var errors = found.Errors.ToList();
        if (intent.TryGetProperty("runFormatting", out var formatting)) { errors.AddRange(RunFormattingExpectations.CheckHistorical(path, formatting)); }
        if (found.Tracking != intent.GetProperty("tracking").GetBoolean()) { errors.Add("Future-edit revision tracking differs."); }
        if (!found.AcceptedParagraphs.SequenceEqual(Strings("accepted"))) { errors.Add("Accepted revision text/paragraph boundaries differ."); }
        if (!found.RejectedParagraphs.SequenceEqual(Strings("rejected"))) { errors.Add("Rejected revision text/paragraph boundaries differ."); }
        if (intent.TryGetProperty("atoms", out var atoms))
        {
            var expected = atoms.EnumerateArray().ToArray();
            if (expected.Length != found.Atoms.Count) { errors.Add("Revision content/membership segment count differs."); }
            for (var i = 0; i < Math.Min(expected.Length, found.Atoms.Count); i++)
            {
                var item = expected[i]; var actual = found.Atoms[i];
                if (actual.Kind != item.GetProperty("kind").GetString() || actual.Text != (item.TryGetProperty("text", out var text) ? text.GetString() : "") || !actual.Changes.SequenceEqual(ExpectedAnnotations(item)))
                { errors.Add("Revision content, attribution or membership differs."); }
            }
        }
        return errors;
        IEnumerable<string?> Strings(string name) => intent.GetProperty(name).EnumerateArray().Select(p => p.GetString());
    }

    private static RevisionHistory Read(ZipArchive zip, string main, string story, List<string> errors, JsonElement? rowIntent,
        JsonElement? rejectedNumbering)
    {
        var content = Load(story); var identities = new HashSet<int>();
        foreach (var revision in content.Descendants().Where(IsRevision))
        {
            if (!int.TryParse((string?)revision.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id < 0 || !identities.Add(id))
            { errors.Add("A native revision identity is invalid or duplicated."); }
            if (revision.Attribute(W + "author") is null) { errors.Add("A native revision author is missing."); }
        }
        if (rowIntent is { } rows) { CheckRowRevisions(content, rows, errors); }
        var part = DocumentPackage.RelatedPart(zip, main, "settings", errors, false); var tracking = false;
        if (part is not null && Load(part).Root?.Element(W + "trackRevisions") is { } flag)
        {
            var value = (string?)flag.Attribute(W + "val");
            if (value is not (null or "true" or "false" or "1" or "0" or "on" or "off")) { errors.Add("The native revision tracking flag is malformed."); }
            tracking = value is not ("false" or "0" or "off");
        }
        var atoms = new List<RevisionAtom>(); var pending = new StringBuilder(); IReadOnlyList<RevisionAnnotation>? pendingChanges = null;
        List<XElement>? marks = rejectedNumbering is null ? null : [];
        var scopeEnds = new List<int>(); XElement? scope = null;
        foreach (var original in content.Descendants(W + "p"))
        {
            marks?.Add(original);
            var nextScope = original.Ancestors().FirstOrDefault(n => n.Name.Namespace == W && n.Name.LocalName is "tc" or "footnote" or "endnote" or "comment" or "hdr" or "ftr" or "body");
            if (scope is not null && scope != nextScope) { scopeEnds.Add(atoms.Count); }
            scope = nextScope;
            var paragraph = new XElement(original);
            DocumentText.DecodeDeletedText(paragraph);
            foreach (var item in DocumentText.Walk(paragraph))
            {
                var node = item.Node;
                if (item.Text.Length != 0) { Add(new("text", item.Text, Annotations(node.Ancestors().Where(IsRevision)))); }
                else if (node.Name.Namespace == W)
                {
                    var kind = node.Name.LocalName switch
                    {
                        "drawing" or "footnoteReference" or "endnoteReference" or "footnoteRef" or "endnoteRef" or "bookmarkStart" or "bookmarkEnd"
                            or "commentReference" or "commentRangeStart" or "commentRangeEnd" => node.Name.LocalName,
                        "fldChar" => "field-" + (string?)node.Attribute(W + "fldCharType"), _ => null
                    };
                    if (kind is not null) { Add(new(kind, "", Annotations(node.Ancestors().Where(IsRevision)))); }
                }
            }
            Add(new("paragraph", "", Annotations(paragraph.Element(W + "pPr")?.Element(W + "rPr")?.Elements().Where(IsRevision) ?? [])));
        }
        scopeEnds.Add(atoms.Count);
        List<XElement>? rejectedMarks = marks is null ? null : [];
        var unsupportedNumbering = marks is not null && (marks.Any(p => p.Parent?.Name != W + "body") ||
            content.Descendants().Any(IsNumberingRevision));
        var accepted = Project("del", null);
        var rejected = Project("ins", rejectedMarks);
        if (rejectedNumbering is { } numbering && rejectedMarks is not null)
        {
            if (unsupportedNumbering || rejectedMarks.Count != rejected.Length) { errors.Add(UnsupportedNumbering); }
            else if (!DocumentNumbering.Labels(zip, main, rejectedMarks).SequenceEqual(numbering.EnumerateArray().Select(label => label.GetString())))
            { errors.Add("Rejected paragraph numbering labels differ."); }
        }
        return new(tracking, accepted, rejected, atoms, errors);
        XDocument Load(string path) { using var stream = (zip.GetEntry(path) ?? throw new InvalidDataException("Missing revision package part.")).Open(); return XDocument.Load(stream); }
        void Add(RevisionAtom atom)
        {
            if (atom.Kind == "text")
            {
                if (pendingChanges is not null && !pendingChanges.SequenceEqual(atom.Changes)) { Flush(); }
                pendingChanges = atom.Changes; pending.Append(atom.Text);
            }
            else { Flush(); atoms.Add(atom); }
        }
        void Flush()
        {
            if (pendingChanges is null) { return; }
            atoms.Add(new("text", pending.ToString(), pendingChanges)); pending.Clear(); pendingChanges = null;
        }
        string[] Project(string omitted, List<XElement>? projectedMarks)
        {
            var result = new List<string>(); var paragraph = new StringBuilder(); var objectRetained = false; var removedMark = false; var boundary = 0;
            var markIndex = 0;
            for (var i = 0; i < atoms.Count; i++)
            {
                var atom = atoms[i]; var skip = atom.Changes.Any(c => c.Kind == omitted);
                if (atom.Kind == "paragraph")
                {
                    removedMark = skip;
                    if (marks is not null && projectedMarks is not null)
                    {
                        var mark = marks[markIndex++];
                        if (!skip) { projectedMarks.Add(mark); }
                        // Only a completely inserted paragraph can disappear without merging its content.
                        else if (mark.Elements().Any(child => child.Name != W + "pPr" && child.Name != W + "ins"))
                        { unsupportedNumbering = true; }
                    }
                }
                if (!skip)
                {
                    if (atom.Kind == "text") { paragraph.Append(atom.Text); }
                    else if (atom.Kind == "paragraph") { result.Add(paragraph.ToString()); paragraph.Clear(); objectRetained = false; }
                    else { objectRetained = true; }
                }
                if (i + 1 != scopeEnds[boundary]) { continue; }
                if (projectedMarks is not null && removedMark) { unsupportedNumbering = true; }
                // A deleted terminal mark has no following paragraph to absorb it.
                // Word retains the final caret paragraph, separately in each cell/story.
                if (paragraph.Length != 0 || objectRetained || omitted == "del" && removedMark) { result.Add(paragraph.ToString()); }
                paragraph.Clear(); objectRetained = false; removedMark = false; boundary++;
            }
            return result.ToArray();
        }
    }

    private static bool IsNumberingRevision(XElement node)
        => node.Name.Namespace == W && (node.Name.LocalName is "pPrChange" or "numberingChange" or "moveFrom" or "moveTo"
            || node.Name == W + "ins" && node.Parent?.Name == W + "numPr");

    private static void CheckRowRevisions(XDocument content, JsonElement intent, List<string> errors)
    {
        // Ordinals are zero-based in the live story. Wrapped and nested rows
        // occupy positions in their own nearest table.
        var tables = content.Descendants(W + "tbl").Select((table, index) => (table, index))
            .ToDictionary(item => item.table, item => item.index);
        var rowOrdinals = new int[tables.Count];
        var observed = new List<RowRevision>();
        foreach (var row in content.Descendants(W + "tr"))
        {
            if (row.Ancestors(W + "tbl").FirstOrDefault() is not { } table) { continue; }
            var ordinal = tables[table];
            var index = rowOrdinals[ordinal]++;
            var marks = row.Element(W + "trPr")?.Elements().Where(IsRevision);
            if (marks is null) { continue; }
            var changes = Annotations(marks);
            if (changes.Length != 0) { observed.Add(new(ordinal, index, changes)); }
        }

        var expected = intent.EnumerateArray().Select(row => new RowRevision(row.GetProperty("table").GetInt32(),
            row.GetProperty("row").GetInt32(), ExpectedAnnotations(row))).OrderBy(row => row.Table).ThenBy(row => row.Row).ToArray();
        var actual = observed.OrderBy(row => row.Table).ThenBy(row => row.Row).ToArray();
        if (expected.Length != actual.Length) { errors.Add("Native table row revision count differs."); }
        for (var index = 0; index < Math.Min(expected.Length, actual.Length); index++)
        {
            var (table, row, changes) = expected[index];
            var resolved = actual[index];
            if (table != resolved.Table || row != resolved.Row || !changes.SequenceEqual(resolved.Changes))
            { errors.Add("Native table row revision placement, direction or attribution differs."); }
        }
    }

    private static bool IsRevision(XElement node) => node.Name == W + "ins" || node.Name == W + "del";
    private static RevisionAnnotation[] Annotations(IEnumerable<XElement> nodes)
        => Sort(nodes.Select(n => new RevisionAnnotation(n.Name.LocalName, (string?)n.Attribute(W + "author") ?? "", (string?)n.Attribute(W + "date"))));
    private static RevisionAnnotation[] ExpectedAnnotations(JsonElement item)
        => Sort(item.GetProperty("changes").EnumerateArray().Select(change => new RevisionAnnotation(change.GetProperty("kind").GetString() ?? "",
            change.GetProperty("author").GetString() ?? "", change.TryGetProperty("date", out var date) ? date.GetString() : null)));
    private static RevisionAnnotation[] Sort(IEnumerable<RevisionAnnotation> values)
        => values.OrderBy(c => c.Kind, StringComparer.Ordinal).ThenBy(c => c.Author, StringComparer.Ordinal).ThenBy(c => c.Date, StringComparer.Ordinal).ToArray();
}
