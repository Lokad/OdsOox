using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Benchmarks;

internal static class ComparisonControls
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static void Verify(string directory, string verification, string output)
    {
        if (Directory.Exists(output)) { throw new IOException("Use a fresh control directory."); }
        var receipt = Qualification.Load(directory, verification);
        var manifest = Workloads.Load(directory); Directory.CreateDirectory(output);
        var originals = Path.GetDirectoryName(verification) ?? throw new InvalidDataException();
        var controls = new List<object>();
        foreach (var name in new[] { "typed-large", "rich-small" })
        {
            var item = manifest.Cases.Single(c => c.Name == name);
            var source = Path.Combine(originals, name + "-Unbounded.xlsx");
            var shaped = Path.Combine(output, name + "-shared.xlsx"); File.Copy(source, shaped);
            using (var zip = ZipFile.Open(shaped, ZipArchiveMode.Update))
            {
                var sheet = Read(zip, "xl/worksheets/sheet1.xml"); var strings = new XElement(S + "sst"); var index = 0;
                foreach (var cell in sheet.Descendants(S + "c").Where(c => (string?)c.Attribute("t") == "inlineStr"))
                {
                    var text = cell.Element(S + "is") ?? throw new InvalidDataException();
                    strings.Add(new XElement(S + "si", text.Nodes())); text.Remove(); cell.SetAttributeValue("t", "s"); cell.Add(new XElement(S + "v", index++));
                }
                Put(zip, "xl/worksheets/sheet1.xml", sheet); Put(zip, "xl/benchmark-strings.xml", new XDocument(strings));
                var relationships = Read(zip, "xl/_rels/workbook.xml.rels");
                relationships.Root?.Add(new XElement(R + "Relationship", new XAttribute("Id", "benchmarkStrings"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings"), new XAttribute("Target", "benchmark-strings.xml")));
                Put(zip, "xl/_rels/workbook.xml.rels", relationships);
                var types = Read(zip, "[Content_Types].xml"); AddType(types, "/xl/benchmark-strings.xml"); Put(zip, "[Content_Types].xml", types);
            }
            Validate(shaped); WorkloadVerification.CheckComparable(shaped, item);
            if (PackageComparison.Compare(source, shaped).NormalizedEqual) { throw new InvalidDataException("The representation control did not change the package."); }
            controls.Add(new { name = name + " shared-string representation", accepted = true, sha256 = Workloads.Hash(shaped) });
            if (name == "typed-large")
            {
                Reject("late-shared-value", shaped, item, zip => Change(zip, "xl/benchmark-strings.xml", xml => xml.Descendants(S + "si").Last().Element(S + "t")?.SetValue("changed")));
                Reject("live-shared-target", shaped, item, zip =>
                {
                    var changed = Read(zip, "xl/benchmark-strings.xml"); changed.Descendants(S + "si").Last().Element(S + "t")?.SetValue("changed");
                    Put(zip, "xl/live-strings.xml", changed);
                    Change(zip, "xl/_rels/workbook.xml.rels", xml => xml.Descendants(R + "Relationship").Single(e => (string?)e.Attribute("Id") == "benchmarkStrings").SetAttributeValue("Target", "live-strings.xml"));
                    Change(zip, "[Content_Types].xml", xml => AddType(xml, "/xl/live-strings.xml"));
                });
                Reject("escaped-literal", shaped, item, zip => Change(zip, "xl/benchmark-strings.xml", xml => xml.Descendants(S + "t").First().Value = "Row 1 🧮 literal _x0041_"));
                Reject("currency-unit", shaped, item, zip => Change(zip, "xl/worksheets/sheet1.xml", xml =>
                    xml.Descendants().Attributes(XName.Get("currency", "urn:oasis:names:tc:opendocument:xmlns:office:1.0")).First().Value = "USD"));
                Reject("currency-format", shaped, item, zip => Change(zip, "xl/worksheets/sheet1.xml", xml =>
                    xml.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "G1").SetAttributeValue("s", "0")));
                Reject("date-system", shaped, item, zip => Change(zip, "xl/workbook.xml", xml =>
                {
                    var properties = xml.Root?.Element(S + "workbookPr") ?? throw new InvalidDataException(); properties.SetAttributeValue("date1904", "1");
                }));
            }
            else
            {
                Reject("rich-binding", shaped, item, zip => Change(zip, "xl/benchmark-strings.xml", xml =>
                    xml.Descendants(S + "rPr").First(e => e.Element(S + "i") is { } italic && (string?)italic.Attribute("val") is not ("0" or "false")).Element(S + "i")?.SetAttributeValue("val", "0")));
                Reject("fill-binding", shaped, item, zip => Change(zip, "xl/worksheets/sheet1.xml", xml => xml.Descendants(S + "c").First().SetAttributeValue("s", "0")));
            }
        }
        foreach (var (name, kind) in new[] { ("formulas-large", "formula"), ("formulas-large", "cache"), ("tables-small", "grid") })
        {
            var item = manifest.Cases.Single(c => c.Name == name); var extension = kind == "grid" ? ".docx" : ".xlsx";
            var source = Path.Combine(originals, name + "-Unbounded" + extension);
            Reject(kind, source, item, zip =>
            {
                if (kind == "grid")
                {
                    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                    Change(zip, "word/document.xml", xml => xml.Descendants(w + "gridCol").Last().SetAttributeValue(w + "w", "1799"));
                }
                else { Change(zip, "xl/worksheets/sheet1.xml", xml => xml.Descendants(S + "c").Last().Element(S + (kind == "formula" ? "f" : "v"))?.SetValue("1")); }
            });
        }
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var item = manifest.Cases.Single(c => c.Name == "paragraphs-small"); var source = Path.Combine(originals, "paragraphs-small-Unbounded.docx");
            var split = Path.Combine(output, "paragraph-run-segmentation.docx"); File.Copy(source, split);
            using (var zip = ZipFile.Open(split, ZipArchiveMode.Update))
            {
                Change(zip, "word/document.xml", xml =>
                {
                    var run = xml.Descendants(w + "r").First(e => e.Element(w + "t")?.Value == "Unicode 🧮 漢字");
                    run.Element(w + "t")?.SetValue("Unicode 🧮 ");
                    run.AddAfterSelf(new XElement(w + "r", new XElement(w + "rPr", new XElement(w + "b", new XAttribute(w + "val", "0"))), new XElement(w + "t", "漢字")));
                });
            }
            Accept("paragraph run segmentation and unspecified Asian weight", split, item);
            var inherited = Path.Combine(output, "paragraph-style-bold.docx"); File.Copy(source, inherited);
            using (var zip = ZipFile.Open(inherited, ZipArchiveMode.Update))
            {
                Change(zip, "word/styles.xml", xml => xml.Root?.Add(new XElement(w + "style", new XAttribute(w + "type", "character"), new XAttribute(w + "styleId", "BenchmarkBold"),
                    new XElement(w + "name", new XAttribute(w + "val", "Benchmark bold")), new XElement(w + "rPr", new XElement(w + "b")))));
                Change(zip, "word/document.xml", xml =>
                {
                    var properties = xml.Descendants(w + "r").First(e => e.Element(w + "t")?.Value == "Unicode 🧮 漢字").Element(w + "rPr") ?? throw new InvalidDataException(); properties.Element(w + "b")?.Remove();
                    properties.Element(w + "rStyle")?.Remove();
                    properties.AddFirst(new XElement(w + "rStyle", new XAttribute(w + "val", "BenchmarkBold")));
                });
            }
            Accept("paragraph character-style bold", inherited, item);
            Reject("late-paragraph-bold", source, item, zip => Change(zip, "word/document.xml", xml => xml.Descendants(w + "r").Last(e => e.Element(w + "t")?.Value == "Unicode 🧮 漢字").Element(w + "rPr")?.Element(w + "b")?.SetAttributeValue(w + "val", "0")));
        }
        File.WriteAllText(Path.Combine(output, "controls.json"), JsonSerializer.Serialize(new
        {
            receipt.Framework, receipt.BuildSdk, receipt.LibrarySha256, receipt.ToolSha256, receipt.ManifestSha256, controls,
            rule = "Accepted alternate packages remain byte-different; every changed-content control is schema-valid and rejected without normalization."
        }, Workloads.Json));

        void Accept(string name, string target, Workload item)
        {
            Validate(target); WorkloadVerification.CheckComparable(target, item);
            controls.Add(new { name, accepted = true, sha256 = Workloads.Hash(target) });
        }

        void Reject(string name, string source, Workload item, Action<ZipArchive> mutate)
        {
            var target = Path.Combine(output, name + Path.GetExtension(source)); File.Copy(source, target);
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Update)) { mutate(zip); }
            Validate(target); var detected = false;
            try { WorkloadVerification.CheckComparable(target, item); }
            catch (InvalidDataException) { detected = true; }
            if (!detected) { throw new InvalidDataException("Comparable intent accepted changed " + name); }
            controls.Add(new { name, accepted = false, schemaValid = true, sha256 = Workloads.Hash(target) });
        }
    }

    private static void AddType(XDocument types, string part) => types.Root?.Add(new XElement(C + "Override", new XAttribute("PartName", part),
        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml")));
    private static XDocument Read(ZipArchive zip, string part)
    { using var input = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing control part.")).Open(); return XDocument.Load(input); }
    private static void Put(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var output = zip.CreateEntry(part).Open(); xml.Save(output); }
    private static void Change(ZipArchive zip, string part, Action<XDocument> mutate)
    { var xml = Read(zip, part); mutate(xml); Put(zip, part, xml); }
    private static void Validate(string path)
    { var errors = TargetValidation.Validate(path); if (errors.Count != 0) { throw new InvalidDataException(string.Join("; ", errors)); } }
}
