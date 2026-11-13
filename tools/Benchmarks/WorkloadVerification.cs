using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Benchmarks;

internal static class WorkloadVerification
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static void Check(string path, Workload workload)
    {
        if (workload.Family == "notes")
        {
            var differences = ContentExpectations.Check(path, Path.Combine(Workloads.Fixtures, "document-expectations.json"), "notes");
            Require(differences.Count == 0, string.Join("; ", differences)); return;
        }
        using var zip = ZipFile.OpenRead(path);
        var roots = Read("_rels/.rels").Root?.Elements(P + "Relationship").Where(e => (string?)e.Attribute("Type") == R.NamespaceName + "/officeDocument").ToArray() ?? [];
        Require(roots.Length == 1, "Expected one live office document.");
        var main = Target("", roots[0]);
        if (workload.Family is "paragraphs" or "tables")
        {
            var paragraphs = 0; var cells = 0;
            using var stream = Entry(main).Open(); using var reader = XmlReader.Create(stream, Settings());
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (reader.NamespaceURI == W && reader.LocalName == "tc") { cells++; }
                if (reader.NamespaceURI != W || reader.LocalName != "p") { continue; }
                using var subtree = reader.ReadSubtree(); var paragraph = XElement.Load(subtree);
                paragraphs++;
                var actual = DocumentText.Read(paragraph);
                var expected = workload.Family == "paragraphs" ? "Paragraph " + I(paragraphs) + ": Unicode 🧮 漢字\ttail"
                    : "R" + I((paragraphs - 1) / 4 + 1) + "C" + I((paragraphs - 1) % 4 + 1) + " 🧮";
                Require(actual == expected, "Document paragraph content differs at " + I(paragraphs));
                if (workload.Family == "paragraphs")
                {
                    Require(paragraph.Elements(W + "r").Any(e => e.Element(W + "t")?.Value == "Unicode 🧮 漢字"
                        && e.Element(W + "rPr")?.Element(W + "b") is { } bold && (string?)bold.Attribute(W + "val") is not ("0" or "false")), "Document bold span differs.");
                }
            }
            Require(paragraphs == workload.Records * (workload.Family == "tables" ? 4 : 1), "Document paragraph count differs.");
            Require(cells == (workload.Family == "tables" ? workload.Records * 4 : 0), "Document table cell count differs.");
            return;
        }
        var workbook = Read(main); var sheets = workbook.Descendants(S + "sheet").ToArray();
        Require(sheets.Length == 1 && (string?)sheets[0].Attribute("name") == "Data", "Workbook sheet count/name differs.");
        var sheetPart = Related(main, (string?)sheets[0].Attribute(R + "id"), "worksheet");
        var stylesPart = Related(main, null, "styles"); var styles = Read(stylesPart);
        var xfs = styles.Root?.Element(S + "cellXfs")?.Elements(S + "xf").ToArray() ?? [];
        var fills = styles.Root?.Element(S + "fills")?.Elements(S + "fill").ToArray() ?? [];
        var ordinal = 0; var rows = workload.Family == "sparse" ? new[] { 1, workload.Records * 50, workload.Records * 100 } : [];
        using (var stream = Entry(sheetPart).Open())
        using (var reader = XmlReader.Create(stream, Settings()))
        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != S || reader.LocalName != "c") { continue; }
                using var subtree = reader.ReadSubtree(); var cell = XElement.Load(subtree);
                var columns = workload.Family == "sparse" ? 2 : workload.Columns;
                Require(ordinal < (workload.Family == "sparse" ? 6 : workload.Records * workload.Columns), "Unexpected extra cell.");
                var row = workload.Family == "sparse" ? rows[ordinal / 2] : ordinal / columns + 1;
                var column = workload.Family == "sparse" ? (ordinal % 2 == 0 ? 1 : 16384) : ordinal % columns + 1;
                ordinal++;
                Require((string?)cell.Attribute("r") == Column(column) + I(row), "Cell attachment/order differs.");
                var type = (string?)cell.Attribute("t"); var value = cell.Element(S + "v")?.Value; var formula = cell.Element(S + "f")?.Value;
                var text = string.Concat(cell.Descendants(S + "t").Select(e => e.Value));
                switch (workload.Family)
                {
                    case "typed":
                        switch (column)
                        {
                            case 1: Number(I(row) + ".25"); break;
                            case 2: Require(type == "b" && value == (row % 2 == 0 ? "1" : "0"), "Boolean type/value differs."); break;
                            case 3: String("Row " + I(row) + " 🧮 literal _x005F_x0041_"); break;
                            case 4: Number("45293"); Require(cell.Descendants().Any(e => e.Name.LocalName == "scalar" && e.Attributes().Any(a => a.Name.LocalName == "date-value" && a.Value == "2024-01-02")), "Original date differs."); break;
                            case 5: Require(type == "n" && decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var duration) && duration == 1.0625m, "Duration differs."); break;
                            case 6: Number("0.125"); break;
                            case 7: Number("12.50"); break;
                            default: String(""); break;
                        }
                        Require(formula is null, "A typed cell became a formula."); break;
                    case "formulas":
                        Number(I(row * column));
                        Require(formula == (column switch { 1 => null, 2 => "A" + I(row) + "*2", _ => "SUM(A" + I(row) + ":B" + I(row) + ")" }), "Formula or cache differs."); break;
                    case "repeated": String("repeat 🧮"); break;
                    case "sparse": String((column == 1 ? "First " : "Last ") + I(row)); break;
                    default:
                        String("R" + I(row) + "C" + I(column) + " bold nested  🧮");
                        var rich = cell.Descendants(S + "r").ToArray();
                        Require(rich.Any(e => e.Element(S + "t")?.Value == "bold" && Flag(e, "b")), "Bold run differs.");
                        Require(rich.Any(e => e.Element(S + "t")?.Value == " nested" && Flag(e, "b") && Flag(e, "i")), "Nested italic/bold run differs.");
                        var style = (int?)cell.Attribute("s") ?? 0;
                        Require(style < xfs.Length, "Cell style binding differs."); var fill = (int?)xfs[style].Attribute("fillId") ?? 0;
                        Require(fill < fills.Length && fills[fill].Descendants(S + "fgColor").Any(e => (string?)e.Attribute("rgb") == "FFDDEEFF"), "Cell fill differs."); break;
                }
                void Number(string expected) => Require(type == "n" && value == expected, "Numeric type/value differs.");
                void String(string expected) => Require(type == "inlineStr" && text == expected, "String type/value differs.");
            }
        }
        Require(ordinal == (workload.Family == "sparse" ? 6 : workload.Records * workload.Columns), "Cell count differs.");

        ZipArchiveEntry Entry(string name) => zip.GetEntry(name) ?? throw new InvalidDataException("Missing live benchmark part: " + name);
        XDocument Read(string name) { using var stream = Entry(name).Open(); using var reader = XmlReader.Create(stream, Settings()); return XDocument.Load(reader); }
        string Related(string owner, string? id, string kind)
        {
            var slash = owner.LastIndexOf('/'); var links = Read(owner[..(slash + 1)] + "_rels/" + owner[(slash + 1)..] + ".rels").Root?.Elements(P + "Relationship");
            var found = links?.Where(e => (id is null || (string?)e.Attribute("Id") == id) && (string?)e.Attribute("Type") == R.NamespaceName + "/" + kind).ToArray() ?? [];
            Require(found.Length == 1, "Missing or ambiguous live benchmark relationship."); return Target(owner, found[0]);
        }
    }

    private static string Target(string owner, XElement link)
    {
        Require((string?)link.Attribute("TargetMode") != "External", "Office parts must be internal.");
        return Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + owner), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
    }
    private static bool Flag(XElement run, string name) => run.Element(S + "rPr")?.Element(S + name) is { } flag && (string?)flag.Attribute("val") is not ("0" or "false");
    private static XmlReaderSettings Settings() => new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
    private static void Require(bool condition, string message) { if (!condition) { throw new InvalidDataException(message); } }
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Column(int value)
    {
        Span<char> text = stackalloc char[3]; var at = 3;
        do { value--; text[--at] = (char)('A' + value % 26); value /= 26; } while (value > 0);
        return new(text[at..]);
    }
}
