using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record DocumentAnnotation(string Author, string? Initials, string? Date,
    DocumentPosition Start, DocumentPosition? End, IReadOnlyList<string> Paragraphs);
public sealed record AnnotationResult(IReadOnlyList<DocumentAnnotation> Annotations, IReadOnlyList<string> Errors);

// Comment identity is interpreted through live references; native IDs and part names
// are representation details, not original-content expectations.
public static class DocumentAnnotations
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static AnnotationResult Read(string path)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var model = Load(zip, errors);
        return new(model.Select(item => item.Value).ToArray(), errors);
    }

    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var model = Load(zip, errors); var expected = intent.EnumerateArray().ToArray();
        Require(model.Count == expected.Length, "Comment count differs.");
        NativeRunProperties? properties = null;
        for (var i = 0; i < Math.Min(model.Count, expected.Length); i++)
        {
            var item = expected[i]; var actual = model[i].Value;
            Require(actual.Author == item.GetProperty("author").GetString(), "Comment author differs.");
            Require(actual.Initials == Optional(item, "initials") && actual.Date == Optional(item, "date"), "Comment initials/date differ.");
            Require(actual.Start == Position(item.GetProperty("start")), "Comment start attachment differs.");
            Require(actual.End == (item.TryGetProperty("end", out var end) && end.ValueKind != JsonValueKind.Null ? Position(end) : null), "Comment end attachment differs.");
            Require(actual.Paragraphs.SequenceEqual(item.GetProperty("paragraphs").EnumerateArray().Select(p => p.GetString() ?? "")), "Comment paragraph content differs.");
            if (item.TryGetProperty("runs", out var runs))
            {
                if (properties is null)
                {
                    var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
                    var styles = main is null ? null : DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
                    if (styles is null) { continue; }
                    properties = new(Read(zip, styles));
                }
                foreach (var run in runs.EnumerateArray())
                {
                    var found = NativeTextSelections.Find(model[i].Body, run.GetProperty("text").GetString() ?? "", run.TryGetProperty("paragraph", out var paragraph) ? paragraph.GetInt32() : null);
                    Require(found.Count == 1, "An intended comment run is missing or ambiguous.");
                    if (found.Count == 1) { foreach (var value in found[0]) { RunFormattingExpectations.CheckProperties(value, run, properties, errors); } }
                }
            }
        }
        return errors;
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        static string? Optional(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;
        static DocumentPosition Position(JsonElement value) => new(value.GetProperty("paragraph").GetInt32(), value.GetProperty("offset").GetInt32());
    }

    private static List<Entry> Load(ZipArchive zip, List<string> errors)
    {
        var result = new List<Entry>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return result; }
        var content = Read(zip, main);
        var markers = new Dictionary<int, Anchor>(); var paragraph = -1; var offset = 0; var order = 0;
        foreach (var node in content.Descendants())
        {
            order++;
            if (node.Name == W + "p") { paragraph++; offset = 0; }
            else if (node.Name == W + "t") { offset += node.Value.Length; }
            else if (node.Name == W + "tab" || node.Name == W + "br" || node.Name == W + "cr") { offset++; }
            else if (node.Name == W + "drawing" && node.Elements().Any(e => e.Name.LocalName == "inline")) { offset++; }
            else if (node.Name == W + "commentRangeStart" || node.Name == W + "commentRangeEnd" || node.Name == W + "commentReference")
            {
                var id = Id(node);
                if (!markers.TryGetValue(id, out var anchor)) { anchor = new(); markers.Add(id, anchor); }
                var position = new DocumentPosition(paragraph, offset);
                if (node.Name.LocalName == "commentRangeStart")
                { if (anchor.Start is not null) { errors.Add("A comment range start is duplicated."); } anchor.Start = position; anchor.StartOrder = order; }
                else if (node.Name.LocalName == "commentRangeEnd")
                { if (anchor.End is not null) { errors.Add("A comment range end is duplicated."); } anchor.End = position; anchor.EndOrder = order; }
                else
                { if (anchor.Reference is not null) { errors.Add("A comment reference is duplicated."); } anchor.Reference = position; anchor.ReferenceOrder = order; }
            }
        }
        var part = DocumentPackage.RelatedPart(zip, main, "comments", errors, markers.Count != 0);
        if (part is null) { return result; }
        var comments = Read(zip, part);
        if (comments.Root?.Name != W + "comments") { errors.Add("The live comment part root is invalid."); return result; }
        var used = new HashSet<int>();
        foreach (var body in comments.Root.Elements(W + "comment"))
        {
            var id = Id(body);
            if (!used.Add(id)) { errors.Add("A comment body identity is duplicated."); }
            if (!markers.TryGetValue(id, out var anchor) || anchor.Reference is null) { errors.Add("A comment body has no live reference."); continue; }
            if ((anchor.Start is null) != (anchor.End is null)) { errors.Add("A comment range has only one endpoint."); }
            if (anchor.Start is not null && anchor.EndOrder < anchor.StartOrder) { errors.Add("A comment range ends before it starts."); }
            var author = (string?)body.Attribute(W + "author");
            if (author is null) { errors.Add("A comment author attribute is missing."); }
            var value = new DocumentAnnotation(author ?? "", (string?)body.Attribute(W + "initials"), (string?)body.Attribute(W + "date"),
                anchor.Start ?? anchor.Reference, anchor.End, body.Descendants(W + "p").Select(Text).ToArray());
            result.Add(new(value, body, anchor.Start is null ? anchor.ReferenceOrder : anchor.StartOrder));
        }
        foreach (var id in markers.Keys) { if (!used.Contains(id)) { errors.Add("A comment anchor has no matching body."); } }
        result.Sort((left, right) => left.Order.CompareTo(right.Order));
        return result;
        int Id(XElement node)
        {
            if (int.TryParse((string?)node.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id >= 0) { return id; }
            errors.Add("A comment identity is not a qualified nonnegative integer."); return -1;
        }
        static string Text(XElement paragraph) => string.Concat(paragraph.Descendants().Select(node => node.Name == W + "t" ? node.Value : node.Name == W + "tab" ? "\t" : node.Name == W + "br" || node.Name == W + "cr" ? "\n" : ""));
    }

    private static XDocument Read(ZipArchive zip, string part)
    { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing annotation package part.")).Open(); return XDocument.Load(stream); }
    private sealed record Entry(DocumentAnnotation Value, XElement Body, int Order);
    private sealed class Anchor
    {
        public DocumentPosition? Start { get; set; }
        public DocumentPosition? End { get; set; }
        public DocumentPosition? Reference { get; set; }
        public int StartOrder { get; set; }
        public int EndOrder { get; set; }
        public int ReferenceOrder { get; set; }
    }
}
