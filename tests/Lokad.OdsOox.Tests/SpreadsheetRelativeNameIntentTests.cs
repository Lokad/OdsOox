using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetRelativeNameIntentTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Fact]
    public async Task AuthoredNamesKeepIndependentOffsetsScopesAndAllOriginalCells()
    { await WithFixture((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "relative-names"))); }

    [Theory]
    [InlineData("offset")]
    [InlineData("row-guard")]
    [InlineData("column-guard")]
    [InlineData("upper-row")]
    [InlineData("upper-column")]
    [InlineData("swapped-axes")]
    [InlineData("absolute-axis")]
    [InlineData("whole-axis")]
    [InlineData("caller-sheet")]
    [InlineData("fixed-sheet")]
    [InlineData("scope")]
    [InlineData("alias")]
    [InlineData("constant")]
    [InlineData("extra-name")]
    [InlineData("hidden-name")]
    [InlineData("source-cache")]
    [InlineData("source-formula")]
    [InlineData("source-empty")]
    [InlineData("source-header")]
    [InlineData("source-extra")]
    [InlineData("sheet-state")]
    [InlineData("calculation")]
    [InlineData("live-sheet")]
    [InlineData("live-workbook")]
    [InlineData("changed-local-copy")]
    [InlineData("changed-local-copy-with-global")]
    public async Task ValidSchemaCannotHideChangedReferenceMeaningOrSourceContent(string change)
    {
        await WithFixture((path, expected) =>
        {
            using (var edit = new Editor(path))
            {
                var previous = edit.Name("Previous");
                switch (change)
                {
                    case "offset": previous.Value = previous.Value.Replace("-1", "-2", StringComparison.Ordinal); break;
                    case "row-guard": previous.Value = previous.Value.Replace("IF(ROW($A1)-1<1,1048577,ROW($A1)-1)", "ROW($A1)-1", StringComparison.Ordinal); break;
                    case "column-guard": previous.Value = previous.Value.Replace("IF(COLUMN(A$1)-1<1,16385,COLUMN(A$1)-1)", "COLUMN(A$1)-1", StringComparison.Ordinal); break;
                    case "upper-row": edit.Name("Next").Value = edit.Name("Next").Value.Replace("IF(ROW($A1)+1>1048576,1048577,ROW($A1)+1)", "1", StringComparison.Ordinal); break;
                    case "upper-column": edit.Name("Next").Value = edit.Name("Next").Value.Replace("IF(COLUMN(A$1)+1>16384,16385,COLUMN(A$1)+1)", "1", StringComparison.Ordinal); break;
                    case "swapped-axes": previous.Value = previous.Value.Replace("ROW($A1)", "SWAP()", StringComparison.Ordinal).Replace("COLUMN(A$1)", "ROW($A1)", StringComparison.Ordinal).Replace("SWAP()", "COLUMN(A$1)", StringComparison.Ordinal); break;
                    case "absolute-axis": edit.Name("MixedColumn").Value = edit.Name("MixedColumn").Value[..^2] + "3)"; break;
                    case "whole-axis": edit.Name("ColumnsWindow").Value = edit.Name("ColumnsWindow").Value.Replace(",0,1)", ",0,2)", StringComparison.Ordinal); break;
                    case "caller-sheet": edit.Name("Dynamic").Value = edit.Name("Dynamic").Value.Replace("INDEX(", "INDEX('Entry O''Brien'!", StringComparison.Ordinal); break;
                    case "fixed-sheet": previous.Value = previous.Value.Replace("'Entry O''Brien'!", "'Other'!", StringComparison.Ordinal); break;
                    case "scope": edit.Name("Step", true).SetAttributeValue("localSheetId", "1"); break;
                    case "alias": edit.Name("AliasPrevious").Value = "Next"; break;
                    case "constant": edit.Name("Rate").Value = "8"; break;
                    case "extra-name": var extra = new XElement(previous); extra.SetAttributeValue("name", "Extra"); previous.Parent?.Add(extra); break;
                    case "hidden-name": previous.SetAttributeValue("hidden", "1"); break;
                    case "source-cache": edit.Cell("E5").Element(S + "v")?.SetValue("44"); break;
                    case "source-formula": edit.Cell("E5").Element(S + "f")?.SetValue("Next"); break;
                    case "source-empty": edit.Cell("J1").RemoveNodes(); edit.Cell("J1").Attribute("t")?.Remove(); break;
                    case "source-header": edit.Cell("A1").Descendants(S + "t").Single().Value = "CHANGED"; break;
                    case "source-extra": edit.Cell("J1").Parent?.Add(new XElement(S + "c", new XAttribute("r", "K1"), new XElement(S + "v", "1"))); break;
                    case "sheet-state": edit.Book.Descendants(S + "sheet").First().SetAttributeValue("state", "hidden"); break;
                    case "calculation": edit.Book.Root?.Element(S + "calcPr")?.SetAttributeValue("fullCalcOnLoad", "0"); break;
                    case "live-sheet": edit.MoveSheet(); edit.Cell("E5").Element(S + "v")?.SetValue("44"); break;
                    case "live-workbook": edit.MoveWorkbook(); edit.Name("Rate").Value = "8"; break;
                    case "changed-local-copy": edit.LocalCopies(); edit.Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "Here" && (string?)n.Attribute("localSheetId") == "1").Value = "$F$7"; break;
                    case "changed-local-copy-with-global": edit.LocalCopies(true); edit.Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "Here" && (string?)n.Attribute("localSheetId") == "1").Value = "$F$7"; break;
                    default: throw new ArgumentException(change);
                }
                edit.Save();
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "relative-names"));
        });
    }

    [Theory]
    [InlineData("zero-predicate")]
    [InlineData("inverted-predicate")]
    [InlineData("parentheses")]
    [InlineData("function-case")]
    [InlineData("index-area")]
    [InlineData("whole-grid")]
    [InlineData("absolute-index")]
    [InlineData("scope-spelling")]
    [InlineData("shared-strings")]
    [InlineData("live-move")]
    [InlineData("local-copies")]
    [InlineData("local-copies-with-global")]
    public async Task EquivalentNativeReferencesAndStoragePassCompleteIntent(string representation)
    {
        await WithFixture((path, expected) =>
        {
            using (var edit = new Editor(path))
            {
                var previous = edit.Name("Previous");
                switch (representation)
                {
                    case "zero-predicate": previous.Value = previous.Value.Replace("<1", "<=0", StringComparison.Ordinal); break;
                    case "inverted-predicate": previous.Value = previous.Value.Replace("IF(ROW($A1)-1<1,1048577,ROW($A1)-1)", "IF(ROW($A1)-1>=1,ROW($A1)-1,1048577)", StringComparison.Ordinal); break;
                    case "parentheses": previous.Value = " ( " + previous.Value + " ) "; break;
                    case "function-case": foreach (var name in edit.Book.Descendants(S + "definedName")) { name.Value = name.Value.ToLowerInvariant(); } break;
                    case "index-area": edit.Name("BaseCell").Value = edit.Name("BaseCell").Value[..^1] + ",1)"; break;
                    case "whole-grid": foreach (var name in edit.Book.Descendants(S + "definedName")) { name.Value = name.Value.Replace("$A$1:$XFD$1048576", "$A:$XFD", StringComparison.Ordinal); } break;
                    case "absolute-index": edit.Name("Here").Value = "INDEX($A$1:$XFD$1048576,6,6)"; edit.Name("HereColumns").Value = "INDEX($A$1:$XFD$1048576,0,1):INDEX($A$1:$XFD$1048576,0,2)"; break;
                    case "scope-spelling": edit.Name("Step", true).SetAttributeValue("localSheetId", "00"); break;
                    case "shared-strings": edit.SharedStrings(); break;
                    case "live-move": edit.MoveSheet(); edit.MoveWorkbook(); break;
                    case "local-copies": edit.LocalCopies(); break;
                    case "local-copies-with-global": edit.LocalCopies(true); break;
                    default: throw new ArgumentException(representation);
                }
                edit.Save();
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "relative-names"));
        });
    }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "relative-names.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expected = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expected, "relative-names")); verify(target, expected);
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
        private XDocument Sheet { get; }
        private XDocument Relationships { get; }
        private XDocument Types { get; }
        private XDocument Roots { get; }

        public Editor(string path)
        {
            zip = ZipFile.Open(path, ZipArchiveMode.Update); Book = Read(bookPath); Sheet = Read(sheetPath);
            Relationships = Read(relsPath); Types = Read("[Content_Types].xml"); Roots = Read("_rels/.rels");
        }
        public XElement Name(string name) => Name(name, false);
        public XElement Name(string name, bool local) => Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == name && (n.Attribute("localSheetId") is not null) == local);
        public XElement Cell(string address) => Sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address);
        public void MoveSheet()
        {
            sheetPath = "xl/worksheets/live-entry.xml";
            Relationships.Root?.Elements(P + "Relationship").Single(n => (string?)n.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/live-entry.xml");
            Override(sheetPath, "worksheet");
        }
        public void MoveWorkbook()
        {
            bookPath = "xl/live-workbook.xml"; relsPath = "xl/_rels/live-workbook.xml.rels";
            Roots.Root?.Elements(P + "Relationship").Single(n => (string?)n.Attribute("Type") == R.NamespaceName + "/officeDocument").SetAttributeValue("Target", bookPath);
            Override(bookPath, "sheet.main");
        }
        public void SharedStrings()
        {
            var strings = new XElement(S + "sst");
            foreach (var cell in Sheet.Descendants(S + "c").Where(c => (string?)c.Attribute("t") == "inlineStr"))
            {
                var runs = cell.Element(S + "is")?.Nodes().Select(n => n is XElement e ? new XElement(e) : n).ToArray() ?? [];
                cell.SetAttributeValue("t", "s"); cell.ReplaceNodes(new XElement(S + "v", strings.Elements().Count())); strings.Add(new XElement(S + "si", runs));
            }
            const string path = "xl/live-strings.xml"; parts.Add(path, new XDocument(strings)); Override(path, "sharedStrings");
            Relationships.Root?.Add(new XElement(P + "Relationship", new XAttribute("Id", "liveStrings"), new XAttribute("Type", R.NamespaceName + "/sharedStrings"), new XAttribute("Target", "live-strings.xml")));
        }
        public void LocalCopies()
            => LocalCopies(false);

        public void LocalCopies(bool keepGlobal)
        {
            foreach (var name in new[] { "Dynamic", "Here", "HereColumns" })
            {
                var original = Name(name); var parent = Assert.IsType<XElement>(original.Parent);
                for (var i = 0; i < 2; i++) { var copy = new XElement(original); copy.SetAttributeValue("localSheetId", i); parent.Add(copy); }
                if (!keepGlobal) { original.Remove(); }
            }
        }
        private void Override(string path, string kind) => Types.Root?.Add(new XElement(C + "Override", new XAttribute("PartName", "/" + path), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml." + kind + "+xml")));
        private XDocument Read(string path) { using var stream = (zip.GetEntry(path) ?? throw new InvalidDataException(path)).Open(); return XDocument.Load(stream); }
        public void Save()
        {
            parts[bookPath] = Book; parts[relsPath] = Relationships; parts[sheetPath] = Sheet; parts["[Content_Types].xml"] = Types; parts["_rels/.rels"] = Roots;
            foreach (var part in parts) { zip.GetEntry(part.Key)?.Delete(); using var stream = zip.CreateEntry(part.Key).Open(); part.Value.Save(stream); }
        }
        public void Dispose() => zip.Dispose();
    }
}
