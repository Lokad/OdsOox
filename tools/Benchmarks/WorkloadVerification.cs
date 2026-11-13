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
        => Check(path, workload, false);

    // This second view accepts alternate OOXML representations while retaining the authored
    // values, units, formulas, characters and run formatting. It never normalizes package bytes.
    public static void CheckComparable(string path, Workload workload)
        => Check(path, workload, true);

    private static void Check(string path, Workload workload, bool comparable)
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
            var paragraphs = 0; var cells = 0; var gridColumns = 0;
            var documentStyles = comparable && workload.Family == "paragraphs" ? Read(Related(main, null, "styles")) : null;
            var definitions = documentStyles?.Root?.Elements(W + "style").ToDictionary(e => (string?)e.Attribute(W + "styleId") ?? "") ?? [];
            using var stream = Entry(main).Open(); using var reader = XmlReader.Create(stream, Settings());
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (reader.NamespaceURI == W && reader.LocalName == "tc")
                {
                    Require(paragraphs == cells, "Document table paragraph/cell attachment differs."); cells++;
                }
                if (reader.NamespaceURI == W && reader.LocalName == "gridCol")
                {
                    gridColumns++;
                    Require(reader.GetAttribute("w", W.NamespaceName) == "1800", "Document table column width differs.");
                }
                if (reader.NamespaceURI != W || reader.LocalName != "p") { continue; }
                using var subtree = reader.ReadSubtree(); var paragraph = XElement.Load(subtree);
                paragraphs++;
                var actual = DocumentText.Read(paragraph);
                var expected = workload.Family == "paragraphs" ? "Paragraph " + I(paragraphs) + ": Unicode 🧮 漢字\ttail"
                    : "R" + I((paragraphs - 1) / 4 + 1) + "C" + I((paragraphs - 1) % 4 + 1) + " 🧮";
                Require(actual == expected, "Document paragraph content differs at " + I(paragraphs));
                if (workload.Family == "paragraphs")
                {
                    if (comparable)
                    {
                        // ODF 1.3 20.193 applies fo:font-weight to Latin script; Asian weight
                        // is a distinct property (20.294), unspecified by this generator.
                        // Check every authored Latin letter independent of run segmentation.
                        var start = ("Paragraph " + I(paragraphs) + ": ").Length;
                        foreach (var item in DocumentText.Walk(paragraph))
                        {
                            if (item.Text.Length > 0 && item.Offset < start + 7 && item.Offset + item.Text.Length > start)
                            { Require(Bold(item.Node.Ancestors(W + "r").FirstOrDefault(), paragraph), "Authored Latin bold formatting differs."); }
                        }
                    }
                    else
                    {
                        Require(paragraph.Elements(W + "r").Any(e => e.Element(W + "t")?.Value == "Unicode 🧮 漢字"
                            && e.Element(W + "rPr")?.Element(W + "b") is { } bold && (string?)bold.Attribute(W + "val") is not ("0" or "false")), "Document bold span differs.");
                    }
                }
            }
            Require(paragraphs == workload.Records * (workload.Family == "tables" ? 4 : 1), "Document paragraph count differs.");
            Require(cells == (workload.Family == "tables" ? workload.Records * 4 : 0), "Document table cell count differs.");
            Require(gridColumns == (workload.Family == "tables" ? 4 : 0), "Document table grid differs.");
            return;

            bool Bold(XElement? run, XElement paragraph)
            {
                var value = On(documentStyles?.Root?.Element(W + "docDefaults")?.Element(W + "rPrDefault")?.Element(W + "rPr")?.Element(W + "b"));
                var standard = (string?)definitions.Values.SingleOrDefault(e => (string?)e.Attribute(W + "type") == "paragraph" && (string?)e.Attribute(W + "default") is "1" or "true" or "on")?.Attribute(W + "styleId");
                Apply((string?)paragraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val") ?? standard);
                Apply((string?)run?.Element(W + "rPr")?.Element(W + "rStyle")?.Attribute(W + "val"));
                return run?.Element(W + "rPr")?.Element(W + "b") is { } direct ? On(direct) : value;
                void Apply(string? id)
                {
                    var chain = new Stack<XElement>(); var seen = new HashSet<string>();
                    while (id is not null)
                    {
                        Require(seen.Add(id) && definitions.ContainsKey(id), "Document run style graph differs.");
                        var style = definitions[id]; chain.Push(style); id = (string?)style.Element(W + "basedOn")?.Attribute(W + "val");
                    }
                    foreach (var style in chain) { if (On(style.Element(W + "rPr")?.Element(W + "b"))) { value = !value; } }
                }
                static bool On(XElement? flag) => flag is not null && (string?)flag.Attribute(W + "val") is not ("0" or "false" or "off");
            }
        }
        var workbook = Read(main); var sheets = workbook.Descendants(S + "sheet").ToArray();
        Require(sheets.Length == 1 && (string?)sheets[0].Attribute("name") == "Data", "Workbook sheet count/name differs.");
        Require((string?)workbook.Root?.Element(S + "workbookPr")?.Attribute("date1904") is not ("1" or "true"), "Workbook date system differs.");
        var sheetPart = Related(main, (string?)sheets[0].Attribute(R + "id"), "worksheet");
        var stylesPart = Related(main, null, "styles"); var styles = Read(stylesPart);
        var xfs = styles.Root?.Element(S + "cellXfs")?.Elements(S + "xf").ToArray() ?? [];
        var fills = styles.Root?.Element(S + "fills")?.Elements(S + "fill").ToArray() ?? [];
        var fonts = styles.Root?.Element(S + "fonts")?.Elements(S + "font").ToArray() ?? [];
        var strings = Array.Empty<XElement>();
        if (comparable)
        {
            var slash = main.LastIndexOf('/');
            var links = Read(main[..(slash + 1)] + "_rels/" + main[(slash + 1)..] + ".rels");
            if (links.Root?.Elements(P + "Relationship").Any(e => (string?)e.Attribute("Type") == R.NamespaceName + "/sharedStrings") == true)
            { strings = Read(Related(main, null, "sharedStrings")).Root?.Elements(S + "si").ToArray() ?? []; }
        }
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
                var textRoot = cell.Element(S + "is");
                if (comparable && type == "s")
                {
                    Require(int.TryParse(value, CultureInfo.InvariantCulture, out var index) && index >= 0 && index < strings.Length, "Shared-string binding differs.");
                    textRoot = strings[index];
                }
                var text = string.Concat(textRoot?.Descendants(S + "t").Select(e => comparable ? Decode(e.Value) : e.Value) ?? []);
                switch (workload.Family)
                {
                    case "typed":
                        switch (column)
                        {
                            case 1: Number(I(row) + ".25"); break;
                            case 2: Require(type == "b" && value == (row % 2 == 0 ? "1" : "0"), "Boolean type/value differs."); break;
                            case 3: String("Row " + I(row) + " 🧮 literal " + (comparable ? "_x0041_" : "_x005F_x0041_")); break;
                            case 4: Number("45293"); Require(SourceOrFormat("date-value", "2024-01-02", comparable && DateFormat()), "Date type/source value differs."); break;
                            case 5: Require(type == "n" && decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var duration) && duration == 1.0625m, "Duration differs."); break;
                            case 6: Number("0.125"); break;
                            case 7:
                                Number("12.50");
                                if (comparable)
                                {
                                    var currencyFormat = Format().Contains("[$CAD", StringComparison.Ordinal) || Format().Contains("\"CAD\"", StringComparison.Ordinal);
                                    Require(currencyFormat && SourceOrFormat("currency", "CAD", true), "Source currency unit CAD is missing, changed or has a conflicting display format.");
                                }
                                break;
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
                        var rich = textRoot?.Elements(S + "r").ToArray() ?? [];
                        if (comparable) { CheckRich(); }
                        else
                        {
                            Require(rich.Any(e => e.Element(S + "t")?.Value == "bold" && Flag(e, "b")), "Bold run differs.");
                            Require(rich.Any(e => e.Element(S + "t")?.Value == " nested" && Flag(e, "b") && Flag(e, "i")), "Nested italic/bold run differs.");
                        }
                        var style = (int?)cell.Attribute("s") ?? 0;
                        Require(style < xfs.Length, "Cell style binding differs."); var fill = (int?)xfs[style].Attribute("fillId") ?? 0;
                        Require(fill < fills.Length && fills[fill].Descendants(S + "fgColor").Any(e => (string?)e.Attribute("rgb") == "FFDDEEFF"), "Cell fill differs."); break;
                }
                void Number(string expected) => Require((type == "n" || comparable && type is null) && (comparable
                    ? decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var actual) && actual == decimal.Parse(expected, CultureInfo.InvariantCulture)
                    : value == expected), "Numeric type/value differs.");
                void String(string expected) => Require((type == "inlineStr" || comparable && type == "s") && text == expected, "String type/value differs at " + Column(column) + I(row));
                bool SourceOrFormat(string attribute, string expected, bool fallback)
                {
                    var name = XName.Get(attribute, "urn:oasis:names:tc:opendocument:xmlns:office:1.0");
                    var values = cell.Descendants(XName.Get("scalar", "urn:lokad:odsoox:source-data:1")).Attributes(name).ToArray();
                    return values.Length == 0 ? fallback : values.Length == 1 && values[0].Value == expected;
                }
                uint FormatId() => (uint?)xfs[(int?)cell.Attribute("s") ?? 0].Attribute("numFmtId") ?? 0;
                string Format() => (string?)styles.Root?.Element(S + "numFmts")?.Elements(S + "numFmt").SingleOrDefault(e => (uint?)e.Attribute("numFmtId") == FormatId())?.Attribute("formatCode") ?? "";
                bool DateFormat() => FormatId() is >= 14 and <= 17 || Format().Contains("yy", StringComparison.OrdinalIgnoreCase);
                void CheckRich()
                {
                    var xf = xfs[(int?)cell.Attribute("s") ?? 0]; var font = fonts[(int?)xf.Attribute("fontId") ?? 0];
                    var prefix = ("R" + I(row) + "C" + I(column) + " ").Length; var offset = 0;
                    foreach (var run in textRoot?.Elements() ?? [])
                    {
                        var content = run.Name == S + "t" ? Decode(run.Value) : string.Concat(run.Elements(S + "t").Select(e => Decode(e.Value)));
                        var properties = run.Element(S + "rPr");
                        var bold = Enabled(properties?.Element(S + "b") ?? font.Element(S + "b"));
                        var italic = Enabled(properties?.Element(S + "i") ?? font.Element(S + "i"));
                        foreach (var character in content)
                        {
                            Require(bold == (offset >= prefix && offset < prefix + 11) && italic == (offset >= prefix + 4 && offset < prefix + 11), "Rich formatting attachment differs.");
                            offset++;
                        }
                    }
                    Require(offset == text.Length, "Rich text attachment differs.");
                }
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
    private static bool Enabled(XElement? flag) => flag is not null && (string?)flag.Attribute("val") is not ("0" or "false");
    private static string Decode(string value)
    {
        if (!value.Contains("_x", StringComparison.Ordinal)) { return value; }
        var decoded = new System.Text.StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            if (index + 6 < value.Length && value[index] == '_' && value[index + 1] == 'x' && value[index + 6] == '_'
                && ushort.TryParse(value.AsSpan(index + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            { decoded.Append((char)code); index += 6; }
            else { decoded.Append(value[index]); }
        }
        return decoded.ToString();
    }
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
