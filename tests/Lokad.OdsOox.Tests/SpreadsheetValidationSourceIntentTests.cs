using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationSourceIntentTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Fact]
    public async Task AuthoredLiveSourcesRetainNamesScopesCallerAreasAndOriginalCells()
    { await WithFixture((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "validation-sources"))); }

    [Theory]
    [InlineData("source-area")]
    [InlineData("named-snapshot")]
    [InlineData("source-scope")]
    [InlineData("caller-sheet")]
    [InlineData("relative-offset")]
    [InlineData("undefined-capture")]
    [InlineData("missing-sheet")]
    [InlineData("binding-omission")]
    [InlineData("extra-binding")]
    [InlineData("whole-grid-binding")]
    [InlineData("changed-duplicate")]
    [InlineData("allow-blank")]
    [InlineData("suppressed-list")]
    [InlineData("message")]
    [InlineData("original-name")]
    [InlineData("source-value")]
    [InlineData("source-cache")]
    [InlineData("source-formula")]
    [InlineData("formula-string-case")]
    [InlineData("source-empty")]
    [InlineData("extra-name")]
    [InlineData("auxiliary-hidden")]
    [InlineData("auxiliary-function")]
    [InlineData("live-sheet")]
    [InlineData("live-workbook")]
    public async Task ValidSchemaCannotHideSourceSnapshotsOrChangedMeaning(string mutation)
    {
        await WithFixture((path, expected) =>
        {
            using (var edit = new Editor(path))
            {
                var fixedSource = edit.Source("D1"); var named = edit.Source("D2");
                switch (mutation)
                {
                    case "source-area": fixedSource.Value = "'Entry'!$A$2:$A$4"; break;
                    case "named-snapshot": named.Value = "'Choices O''Brien'!$A$2:$A$5"; break;
                    case "source-scope": named.SetAttributeValue("localSheetId", "1"); break;
                    case "caller-sheet": edit.Source("D3").Value = "'Entry'!$A$2:$A$5"; break;
                    case "relative-offset": edit.Source("F6").Value = edit.Source("F6").Value.Replace("-2", "-1", StringComparison.Ordinal); break;
                    case "undefined-capture": edit.Source("D9").Value = "7"; break;
                    case "missing-sheet": edit.Source("D10").Value = "'Entry'!$A$2:$A$5"; break;
                    case "binding-omission": edit.Rule("D1").Remove(); edit.Recount(); break;
                    case "extra-binding": edit.Rule("D1").SetAttributeValue("sqref", "D1 J12"); break;
                    case "whole-grid-binding": edit.Rule("D1").SetAttributeValue("sqref", "A1:XFD1048576"); break;
                    case "changed-duplicate": var duplicate = new XElement(edit.Rule("D1")); duplicate.Element(S + "formula1")?.SetValue("Rate"); edit.Rules.Add(duplicate); edit.Recount(); break;
                    case "allow-blank": edit.Rule("D1").SetAttributeValue("allowBlank", "1"); break;
                    case "suppressed-list": edit.Rule("D4").SetAttributeValue("showDropDown", "0"); break;
                    case "message": edit.Rule("D2").SetAttributeValue("prompt", "Changed"); break;
                    case "original-name": edit.Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "Rate").Value = "8"; break;
                    case "source-value": edit.Cell("A2").Descendants(S + "t").Single().Value = "Changed"; break;
                    case "source-cache": edit.Cell("F1").Element(S + "v")?.SetValue("33"); break;
                    case "source-formula": edit.Cell("F1").Element(S + "f")?.SetValue("SUM(H2:H2)"); break;
                    case "formula-string-case": edit.Cell("H4").Element(S + "f")?.SetValue("\"keep Case _x005F_x0041_\""); break;
                    case "source-empty": edit.Cell("J1").RemoveNodes(); edit.Cell("J1").Attribute("t")?.Remove(); break;
                    case "extra-name": var extra = new XElement(fixedSource); extra.SetAttributeValue("name", "UnusedExtra"); edit.Book.Root?.Element(S + "definedNames")?.Add(extra); break;
                    case "auxiliary-hidden": fixedSource.SetAttributeValue("hidden", "0"); break;
                    case "auxiliary-function": fixedSource.SetAttributeValue("function", "1"); break;
                    case "live-sheet": edit.MoveSheet(); edit.Cell("A2").Descendants(S + "t").Single().Value = "Changed"; break;
                    case "live-workbook": edit.MoveWorkbook(); fixedSource.Value = "'Entry'!$A$2:$A$4"; break;
                    default: throw new ArgumentException(mutation);
                }
                edit.Save();
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "validation-sources"));
        });
    }

    [Theory]
    [InlineData("helper-name")]
    [InlineData("reference-index")]
    [InlineData("binding-split")]
    [InlineData("duplicate")]
    [InlineData("irrelevant-list-operands")]
    [InlineData("boolean-spelling")]
    [InlineData("live-move")]
    public async Task EquivalentSourceReferencesAndBindingLayoutsPass(string representation)
    {
        await WithFixture((path, expected) =>
        {
            using (var edit = new Editor(path))
            {
                switch (representation)
                {
                    case "helper-name": var name = edit.Source("D1"); var old = name.Attribute("name")?.Value ?? ""; name.SetAttributeValue("name", "_Alternate.Source"); foreach (var f in edit.AllSheets.SelectMany(n => n.Descendants(S + "formula1"))) { if (f.Value == old) { f.Value = "_Alternate.Source"; } } break;
                    case "reference-index": edit.Source("D1").Value = "INDEX('Entry'!$A:$XFD,2,1):INDEX('Entry'!$A:$XFD,5,1)"; break;
                    case "binding-split": var rectangle = edit.Rule("D11:E12"); rectangle.SetAttributeValue("sqref", "D11 E11 D12 E12"); break;
                    case "duplicate": edit.Rules.Add(new XElement(edit.Rule("D1"))); edit.Recount(); break;
                    case "irrelevant-list-operands": edit.Rule("D1").SetAttributeValue("operator", "notEqual"); edit.Rule("D1").Add(new XElement(S + "formula2", "999")); break;
                    case "boolean-spelling": foreach (var n in edit.AllSheets.SelectMany(n => n.Descendants(S + "dataValidation"))) { foreach (var a in n.Attributes().Where(a => a.Name.LocalName is "allowBlank" or "showDropDown" or "showInputMessage" or "showErrorMessage")) { a.Value = a.Value == "1" ? "true" : "false"; } } break;
                    case "live-move": edit.MoveSheet(); edit.MoveWorkbook(); break;
                    default: throw new ArgumentException(representation);
                }
                edit.Save();
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "validation-sources"));
        });
    }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "validation-sources.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expected = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expected, "validation-sources")); verify(target, expected);
        }
        finally { File.Delete(source); File.Delete(target); }
    }

    private sealed class Editor : IDisposable
    {
        private readonly ZipArchive zip;
        private readonly Dictionary<string, XDocument> parts = new(StringComparer.Ordinal);
        private string bookPath = "xl/workbook.xml";
        private string relsPath = "xl/_rels/workbook.xml.rels";
        private string sheetPath = "xl/worksheets/sheet1.xml";
        public XDocument Book { get; }
        private XDocument Relationships { get; }
        private XDocument Types { get; }
        private XDocument Roots { get; }
        private XDocument Sheet { get; }
        public IReadOnlyList<XDocument> AllSheets { get; }
        public XElement Rules => Sheet.Descendants(S + "dataValidations").Single();
        public Editor(string path)
        {
            zip = ZipFile.Open(path, ZipArchiveMode.Update); Book = Read(bookPath); Relationships = Read(relsPath); Types = Read("[Content_Types].xml"); Roots = Read("_rels/.rels"); Sheet = Read(sheetPath);
            AllSheets = [Sheet, Read("xl/worksheets/sheet2.xml")];
        }
        public XElement Rule(string address) => Rules.Elements(S + "dataValidation").Single(n => (string?)n.Attribute("sqref") == address);
        public XElement Source(string address)
        {
            var formula = Rule(address).Element(S + "formula1")?.Value ?? ""; var separator = formula.LastIndexOf('!'); var name = formula[(separator + 1)..];
            return Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == name);
        }
        public XElement Cell(string address) => Sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == address);
        public void Recount() => Rules.SetAttributeValue("count", Rules.Elements(S + "dataValidation").Count());
        public void MoveSheet()
        {
            var next = "xl/worksheets/live.xml"; parts.Remove(sheetPath); parts.Add(next, Sheet);
            Relationships.Root?.Elements(P + "Relationship").Single(n => (string?)n.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/live.xml");
            Types.Root?.Elements(C + "Override").Single(n => (string?)n.Attribute("PartName") == "/" + sheetPath).SetAttributeValue("PartName", "/" + next);
            sheetPath = next;
        }
        public void MoveWorkbook()
        {
            const string next = "xl/live.xml"; const string nextRels = "xl/_rels/live.xml.rels"; parts.Remove(bookPath); parts.Add(next, Book); parts.Remove(relsPath); parts.Add(nextRels, Relationships);
            Roots.Root?.Elements(P + "Relationship").Single(n => (string?)n.Attribute("Target") == bookPath).SetAttributeValue("Target", next);
            Types.Root?.Elements(C + "Override").Single(n => (string?)n.Attribute("PartName") == "/" + bookPath).SetAttributeValue("PartName", "/" + next);
            bookPath = next; relsPath = nextRels;
        }
        public void Save()
        {
            foreach (var (name, doc) in parts) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); doc.Save(stream); }
        }
        private XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException(part)).Open(); var doc = XDocument.Load(stream); parts.Add(part, doc); return doc; }
        public void Dispose() => zip.Dispose();
    }
}
