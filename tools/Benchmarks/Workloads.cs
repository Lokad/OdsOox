using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Benchmarks;

internal sealed record Workload(string Name, string Family, int Records, int LogicalRows, int Columns, string Source, string Sha256);
internal sealed record WorkloadManifest(int Version, string Provenance, IReadOnlyList<Workload> Cases);

internal static class Workloads
{
    private const string Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private const string Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private const string Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private const string Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    internal static string Fixtures => Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static WorkloadManifest Load(string directory)
    {
        var manifest = JsonSerializer.Deserialize<WorkloadManifest>(File.ReadAllBytes(Path.Combine(directory, "workloads.json")))
            ?? throw new InvalidDataException("Missing benchmark manifest.");
        if (manifest.Version != 1 || manifest.Cases.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != manifest.Cases.Count)
        { throw new InvalidDataException("Unsupported or ambiguous benchmark manifest."); }
        foreach (var item in manifest.Cases)
        {
            if (item.Name.Length == 0 || item.Name.AsSpan().IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyz0123456789-") >= 0
                || item.Source != Path.GetFileName(item.Source) || Hash(Path.Combine(directory, item.Source)) != item.Sha256)
            { throw new InvalidDataException("Benchmark source identity changed: " + item.Name); }
        }
        return manifest;
    }

    public static void Prepare(string directory)
    {
        if (Directory.Exists(directory)) { throw new IOException("Use a new workload directory so prior inputs and results remain intact."); }
        Directory.CreateDirectory(directory);
        var cases = new List<Workload>();
        foreach (var family in new[] { "typed", "rich", "formulas", "repeated", "sparse", "paragraphs", "tables" })
        {
            foreach (var records in new[] { 100, 10000 })
            {
                var name = family + (records == 100 ? "-small" : "-large");
                var document = family is "paragraphs" or "tables";
                var source = name + (document ? ".odt" : ".ods");
                var xml = Path.Combine(directory, name + (document ? ".odt.xml" : ".ods.xml"));
                Write(xml, family, records);
                FixturePackaging.Create(xml, Path.Combine(directory, source));
                var columns = family switch { "typed" => 8, "rich" => 4, "formulas" => 3, "repeated" => 8, "sparse" => 16384, "tables" => 4, _ => 0 };
                cases.Add(new(name, family, records, family == "sparse" ? records * 100 : records, columns, source, Hash(Path.Combine(directory, source))));
            }
        }
        var notes = Path.Combine(directory, "document-features.odt");
        FixturePackaging.Create(Path.Combine(Fixtures, "notes.odt.xml"), notes);
        cases.Add(new("document-features", "notes", 1, 0, 0, "document-features.odt", Hash(notes)));
        File.WriteAllText(Path.Combine(directory, "workloads.json"), JsonSerializer.Serialize(new WorkloadManifest(1,
            "MIT analytic generators and the existing qualified note/list/table/image/navigation fixture; no external documents.", cases), Json));
    }

    public static string Hash(string path)
    { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }

    private static void Write(string path, string family, int count)
    {
        using var file = File.Create(path);
        using var w = XmlWriter.Create(file, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false });
        w.WriteStartDocument();
        w.WriteStartElement("office", "document-content", Office);
        foreach (var (prefix, ns) in new[] { ("table", Table), ("text", Text), ("style", Style), ("fo", Fo),
            ("of", "urn:oasis:names:tc:opendocument:xmlns:of:1.2") }) { w.WriteAttributeString("xmlns", prefix, null, ns); }
        Attribute("office", "version", Office, "1.3");
        Start("office", "automatic-styles", Office);
        StyleDefinition("Bold", "text", "text-properties", () => Attribute("fo", "font-weight", Fo, "bold"));
        StyleDefinition("Italic", "text", "text-properties", () => Attribute("fo", "font-style", Fo, "italic"));
        StyleDefinition("Tint", "table-cell", "table-cell-properties", () => Attribute("fo", "background-color", Fo, "#ddeeff"));
        StyleDefinition("Width", "table-column", "table-column-properties", () => Attribute("style", "column-width", Style, "90pt"));
        End();
        Start("office", "body", Office);
        if (family is "paragraphs" or "tables")
        {
            Start("office", "text", Office);
            if (family == "paragraphs")
            {
                for (var index = 1; index <= count; index++)
                {
                    Start("text", "p", Text);
                    w.WriteString("Paragraph " + Invariant(index) + ": ");
                    Start("text", "span", Text); Attribute("text", "style-name", Text, "Bold");
                    w.WriteString("Unicode 🧮 漢字"); End();
                    Start("text", "tab", Text); End(); w.WriteString("tail"); End();
                }
            }
            else
            {
                Start("table", "table", Table); Attribute("table", "name", Table, "Data");
                Start("table", "table-column", Table); Attribute("table", "number-columns-repeated", Table, "4"); Attribute("table", "style-name", Table, "Width"); End();
                for (var row = 1; row <= count; row++)
                {
                    Start("table", "table-row", Table);
                    for (var column = 1; column <= 4; column++)
                    { Start("table", "table-cell", Table); Paragraph("R" + Invariant(row) + "C" + Invariant(column) + " 🧮"); End(); }
                    End();
                }
                End();
            }
            End();
        }
        else
        {
            Start("office", "spreadsheet", Office);
            Start("table", "table", Table); Attribute("table", "name", Table, "Data");
            var columns = family switch { "typed" => 8, "rich" => 4, "formulas" => 3, "repeated" => 8, _ => 16384 };
            Start("table", "table-column", Table); Attribute("table", "number-columns-repeated", Table, Invariant(columns)); End();
            if (family == "sparse")
            {
                SparseRow(1); BlankRows(count * 50 - 2); SparseRow(count * 50); BlankRows(count * 50 - 1); SparseRow(count * 100);
            }
            else if (family == "repeated")
            {
                Start("table", "table-row", Table); Attribute("table", "number-rows-repeated", Table, Invariant(count));
                Start("table", "table-cell", Table); Attribute("table", "number-columns-repeated", Table, "8");
                Attribute("office", "value-type", Office, "string"); Paragraph("repeat 🧮"); End(); End();
            }
            else
            {
                for (var row = 1; row <= count; row++)
                {
                    Start("table", "table-row", Table);
                    if (family == "typed")
                    {
                        Scalar("float", "value", Invariant(row) + ".25");
                        Scalar("boolean", "boolean-value", row % 2 == 0 ? "true" : "false");
                        String("Row " + Invariant(row) + " 🧮 literal _x0041_");
                        Scalar("date", "date-value", "2024-01-02");
                        Scalar("time", "time-value", "PT25H30M");
                        Scalar("percentage", "value", "0.125");
                        Start("table", "table-cell", Table); Attribute("office", "value-type", Office, "currency"); Attribute("office", "value", Office, "12.50"); Attribute("office", "currency", Office, "CAD"); End();
                        String("");
                    }
                    else if (family == "formulas")
                    {
                        Scalar("float", "value", Invariant(row));
                        Formula("[.A" + Invariant(row) + "]*2", row * 2);
                        Formula("SUM([.A" + Invariant(row) + ":.B" + Invariant(row) + "])", row * 3);
                    }
                    else
                    {
                        for (var column = 1; column <= 4; column++)
                        {
                            Start("table", "table-cell", Table); Attribute("office", "value-type", Office, "string"); Attribute("table", "style-name", Table, "Tint");
                            Start("text", "p", Text); w.WriteString("R" + Invariant(row) + "C" + Invariant(column) + " ");
                            Start("text", "span", Text); Attribute("text", "style-name", Text, "Bold"); w.WriteString("bold");
                            Start("text", "span", Text); Attribute("text", "style-name", Text, "Italic"); w.WriteString(" nested"); End(); End();
                            Start("text", "s", Text); Attribute("text", "c", Text, "2"); End(); w.WriteString("🧮"); End(); End();
                        }
                    }
                    End();
                }
            }
            End(); End();
        }
        End(); End(); w.WriteEndDocument();

        void StyleDefinition(string name, string kind, string properties, Action attributes)
        {
            Start("style", "style", Style); Attribute("style", "name", Style, name); Attribute("style", "family", Style, kind);
            Start("style", properties, Style); attributes(); End(); End();
        }
        void BlankRows(int rows)
        {
            Start("table", "table-row", Table); Attribute("table", "number-rows-repeated", Table, Invariant(rows));
            Start("table", "table-cell", Table); End(); End();
        }
        void SparseRow(int index)
        {
            Start("table", "table-row", Table); String("First " + Invariant(index));
            Start("table", "table-cell", Table); Attribute("table", "number-columns-repeated", Table, "16382"); End();
            String("Last " + Invariant(index)); End();
        }
        void Scalar(string kind, string attribute, string value)
        { Start("table", "table-cell", Table); Attribute("office", "value-type", Office, kind); Attribute("office", attribute, Office, value); End(); }
        void String(string value)
        { Start("table", "table-cell", Table); Attribute("office", "value-type", Office, "string"); Paragraph(value); End(); }
        void Formula(string expression, int cache)
        {
            Start("table", "table-cell", Table); Attribute("office", "value-type", Office, "float");
            Attribute("office", "value", Office, Invariant(cache)); Attribute("table", "formula", Table, "of:=" + expression); End();
        }
        void Paragraph(string value) { Start("text", "p", Text); w.WriteString(value); End(); }
        void Start(string prefix, string local, string ns) => w.WriteStartElement(prefix, local, ns);
        void Attribute(string prefix, string local, string ns, string value) => w.WriteAttributeString(prefix, local, ns, value);
        void End() => w.WriteEndElement();
    }
    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
