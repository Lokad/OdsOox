using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetListValidationIntentTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Fact]
    public async Task AuthoredListsKeepOriginalCellsNamesAndIndependentLiteralSources()
    { await WithFixture((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "list-validation"))); }

    [Theory]
    [InlineData("item-text")]
    [InlineData("item-order")]
    [InlineData("duplicate")]
    [InlineData("missing-item")]
    [InlineData("long-tail")]
    [InlineData("literal-escape")]
    [InlineData("eight-digit-escape")]
    [InlineData("dropdown")]
    [InlineData("binding")]
    [InlineData("blank-policy")]
    [InlineData("formula-dependency")]
    [InlineData("relative-source")]
    [InlineData("out-of-grid-source")]
    [InlineData("shadow")]
    [InlineData("capture-undefined")]
    [InlineData("capture-missing-sheet")]
    [InlineData("source-value")]
    [InlineData("source-empty")]
    [InlineData("source-formula")]
    [InlineData("source-text")]
    [InlineData("source-name")]
    [InlineData("visible-helper")]
    [InlineData("extra-helper-data")]
    [InlineData("live-helper")]
    [InlineData("live-original")]
    [InlineData("live-workbook")]
    [InlineData("source-range-on-original")]
    [InlineData("inline-escape")]
    public async Task ValidSchemaCannotHideChangedListStateOrOriginalData(string change)
    {
        await WithFixture((path, expected) =>
        {
            using (var edit = new Editor(path))
            {
                var first = edit.Rule("A2"); var definition = edit.Definition(first); var items = edit.Items(definition);
                switch (change)
                {
                    case "inline-escape":
                        edit.InlineUrl();
                        var inline = edit.Originals[1].Descendants(S + "formula1").Single();
                        inline.Value = inline.Value.Replace("_x005F_", "", StringComparison.Ordinal); break;
                    case "item-text": SetText(items[0], "CHANGED"); break;
                    case "item-order": var old = Text(items[0]); SetText(items[0], Text(items[1])); SetText(items[1], old); break;
                    case "duplicate": SetText(items[4], ""); break;
                    case "missing-item": items[4].Remove(); break;
                    case "long-tail": var item = edit.Items(edit.Definition(edit.Rule("C2")))[0]; SetText(item, Text(item)[..255]); break;
                    case "literal-escape": items[7].Descendants(S + "t").Single().Value = items[7].Descendants(S + "t").Single().Value.Replace("_x005F_", "", StringComparison.Ordinal); break;
                    case "eight-digit-escape": items[7].Descendants(S + "t").Single().Value = items[7].Descendants(S + "t").Single().Value.Replace("🧮", "_x0001F9EE_", StringComparison.Ordinal); break;
                    case "dropdown": edit.Rule("B2").SetAttributeValue("showDropDown", "0"); break;
                    case "binding": first.SetAttributeValue("sqref", "A6"); break;
                    case "blank-policy": first.SetAttributeValue("allowBlank", "1"); break;
                    case "formula-dependency":
                        var cached = Text(items[0]); items[0].RemoveNodes(); items[0].SetAttributeValue("t", "str");
                        items[0].Add(new XElement(S + "f", "\"CHANGED\""), new XElement(S + "v", Encode(cached))); break;
                    case "relative-source": definition.Value = definition.Value.Replace("$", "", StringComparison.Ordinal); break;
                    case "out-of-grid-source": foreach (var cell in items) { cell.Remove(); } definition.Value = definition.Value[..(definition.Value.LastIndexOf('!') + 1)] + "$XFE$1:$XFE$9"; break;
                    case "shadow": var shadow = new XElement(definition); shadow.SetAttributeValue("localSheetId", "0"); shadow.Value = edit.Definition(edit.Rule("C2")).Value; definition.Parent?.Add(shadow); break;
                    case "capture-undefined": var capture = new XElement(definition); capture.SetAttributeValue("name", "_OdsOoxList3"); definition.Parent?.Add(capture); break;
                    case "capture-missing-sheet":
                        edit.HelperSheet.SetAttributeValue("name", "_OdsOoxValidation3");
                        foreach (var source in edit.Book.Descendants(S + "definedName").Where(n => n.Value.Contains('!')))
                        { source.Value = "'_OdsOoxValidation3'" + source.Value[source.Value.LastIndexOf('!')..]; } break;
                    case "source-value": edit.Cell("E2").Element(S + "v")?.SetValue("100"); break;
                    case "source-empty": edit.Cell("D2").RemoveNodes(); edit.Cell("D2").Attribute("t")?.Remove(); break;
                    case "source-formula": edit.Cell("F2").Element(S + "f")?.SetValue("0"); break;
                    case "source-text": SetText(edit.Cell("A1"), "CHANGED"); break;
                    case "source-name": edit.Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "_OdsOoxList1").Value = "9"; break;
                    case "visible-helper": edit.HelperSheet.SetAttributeValue("state", "visible"); break;
                    case "extra-helper-data": var extra = new XElement(items[0]); extra.SetAttributeValue("r", "B1"); SetText(extra, "extra"); items[0].Parent?.Add(extra); break;
                    case "live-helper": edit.MoveHelper(); SetText(items[0], "CHANGED"); break;
                    case "live-original": edit.MoveOriginal(); edit.Cell("F2").Element(S + "v")?.SetValue("100"); break;
                    case "live-workbook": edit.MoveWorkbook(); edit.Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == "_OdsOoxList1").Value = "9"; break;
                    case "source-range-on-original":
                        var empty = edit.Definition(edit.Rule("D2")); edit.Items(empty).Single().Remove(); empty.Value = "'Entry'!$D$2:$D$2"; break;
                    default: throw new ArgumentException(change);
                }
                edit.Save();
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "list-validation"));
        });
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("horizontal")]
    [InlineData("shared-strings")]
    [InlineData("local-name")]
    [InlineData("split-bindings")]
    [InlineData("simple-inline")]
    [InlineData("two-helper-sheets")]
    [InlineData("live-move")]
    [InlineData("unused-second-operand")]
    [InlineData("undefined-name-case")]
    [InlineData("inline-escaped-text")]
    public async Task EquivalentNativeStorageStillPassesCompleteIntent(string representation)
    {
        await WithFixture((path, expected) =>
        {
            using (var edit = new Editor(path))
            {
                switch (representation)
                {
                    case "inline-escaped-text": edit.InlineUrl(); break;
                    case "unused-second-operand":
                        foreach (var rule in edit.Originals.SelectMany(d => d.Descendants(S + "dataValidation")).Where(r => (string?)r.Attribute("type") == "list"))
                        { rule.Add(new XElement(S + "formula2", "0")); }
                        break;
                    case "undefined-name-case": edit.Cell("F2").Element(S + "f")?.SetValue("_odsooxlist3"); break;
                    case "rename": edit.Rename(); break;
                    case "horizontal": edit.Horizontal(); break;
                    case "shared-strings": edit.SharedStrings(); break;
                    case "local-name":
                        edit.Definition(edit.Rule("A2")).SetAttributeValue("localSheetId", "00");
                        foreach (var rule in edit.Originals.SelectMany(d => d.Descendants(S + "dataValidation")))
                        {
                            if ((string?)rule.Attribute("type") == "list") { rule.SetAttributeValue("operator", "lessThan"); }
                            foreach (var flag in rule.Attributes().Where(a => a.Name.LocalName is "allowBlank" or "showDropDown" or "showInputMessage" or "showErrorMessage"))
                            { flag.Value = flag.Value == "1" ? "true" : "false"; }
                        }
                        break;
                    case "split-bindings":
                        var region = edit.Rule("A3:B5"); var copy = new XElement(region); region.SetAttributeValue("sqref", "A3:A5"); copy.SetAttributeValue("sqref", "B3:B5"); region.AddAfterSelf(copy);
                        var parent = Assert.IsType<XElement>(region.Parent); parent.SetAttributeValue("count", parent.Elements(S + "dataValidation").Count()); break;
                    case "simple-inline":
                        var source = edit.Definition(edit.Rule("B2")); var name = (string?)source.Attribute("name");
                        foreach (var rule in edit.Originals.SelectMany(d => d.Descendants(S + "dataValidation")).Where(r => r.Element(S + "formula1")?.Value == name))
                        { rule.Element(S + "formula1")?.SetValue("\"b,a\""); }
                        foreach (var cell in edit.Items(source)) { cell.Remove(); } source.Remove(); break;
                    case "two-helper-sheets": edit.SeparateUrl(); break;
                    case "live-move": edit.MoveHelper(); edit.MoveOriginal(); edit.MoveWorkbook(); break;
                    default: throw new ArgumentException(representation);
                }
                edit.Save();
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "list-validation"));
        });
    }

    private static string Text(XElement cell) => string.Concat(cell.Descendants(S + "t").Select(t =>
        Regex.Replace(t.Value, "_x([0-9A-Fa-f]{4})_", m => ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString())));
    private static string Encode(string value) => value.Replace("_x", "_x005F_x", StringComparison.Ordinal)
        .Replace("\r", "_x000D_", StringComparison.Ordinal).Replace("\n", "_x000A_", StringComparison.Ordinal).Replace("\t", "_x0009_", StringComparison.Ordinal);
    private static void SetText(XElement cell, string value)
    { cell.SetAttributeValue("t", "inlineStr"); cell.ReplaceNodes(new XElement(S + "is", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Encode(value)))); }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "list-validation.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expected = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expected, "list-validation")); verify(target, expected);
        }
        finally { File.Delete(source); File.Delete(target); }
    }

    private sealed class Editor : IDisposable
    {
        private readonly ZipArchive zip;
        private readonly XDocument relationships;
        private readonly XDocument contentTypes;
        private readonly XDocument rootRelationships;
        private readonly Dictionary<string, XDocument> added = new(StringComparer.Ordinal);
        private string bookPath = "xl/workbook.xml";
        private string relsPath = "xl/_rels/workbook.xml.rels";
        private string originalPath = "xl/worksheets/sheet1.xml";
        private string helperPath;
        public XDocument Book { get; }
        public XDocument Main { get; }
        public XDocument Helper { get; }
        public XElement HelperSheet { get; }
        public IReadOnlyList<XDocument> Originals { get; }

        public Editor(string path)
        {
            zip = ZipFile.Open(path, ZipArchiveMode.Update); Book = Read(bookPath); relationships = Read(relsPath);
            contentTypes = Read("[Content_Types].xml"); rootRelationships = Read("_rels/.rels"); Main = Read(originalPath);
            HelperSheet = Assert.Single(Book.Descendants(S + "sheet"), s => (string?)s.Attribute("state") == "veryHidden");
            helperPath = Target(HelperSheet); Helper = Read(helperPath);
            var others = Book.Descendants(S + "sheet").Where(s => s != HelperSheet).Skip(1).Select(s => (Part: Target(s), Document: Read(Target(s)))).ToArray();
            foreach (var other in others) { added.Add(other.Part, other.Document); }
            Originals = new[] { Main }.Concat(others.Select(s => s.Document)).ToArray();
        }
        public XElement Rule(string area) => Main.Descendants(S + "dataValidation").Single(r => (string?)r.Attribute("sqref") == area);
        public XElement Cell(string address) => Main.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address);
        public XElement Definition(XElement rule) => Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == rule.Element(S + "formula1")?.Value);
        public void InlineUrl()
        {
            var rule = Originals[1].Descendants(S + "dataValidation").Single(); var definition = Definition(rule);
            var entries = Items(definition).Select(Text).ToArray();
            rule.Element(S + "formula1")?.SetValue(Encode("\"" + string.Join(",", entries) + "\""));
            foreach (var cell in Items(definition)) { cell.Remove(); } definition.Remove();
        }
        public XElement[] Items(XElement name)
        {
            var range = name.Value[(name.Value.LastIndexOf('!') + 1)..].Split(':'); var first = Coordinate(range[0]); var last = Coordinate(range[^1]);
            Assert.Equal(first.Column, last.Column); var cells = Helper.Descendants(S + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
            return Enumerable.Range(first.Row, last.Row - first.Row + 1).Select(row => cells[first.Column + row.ToString(CultureInfo.InvariantCulture)]).ToArray();
        }
        public void MoveHelper()
        { helperPath = "xl/worksheets/live-list-source.xml"; Relationship(HelperSheet).SetAttributeValue("Target", "worksheets/live-list-source.xml"); Override(helperPath, "worksheet"); }
        public void MoveOriginal()
        {
            originalPath = "xl/worksheets/live-entry.xml"; Relationship(Book.Descendants(S + "sheet").Single(s => (string?)s.Attribute("name") == "Entry")).SetAttributeValue("Target", "worksheets/live-entry.xml"); Override(originalPath, "worksheet");
        }
        public void MoveWorkbook()
        {
            bookPath = "xl/live-workbook.xml"; relsPath = "xl/_rels/live-workbook.xml.rels";
            rootRelationships.Root?.Elements(P + "Relationship").Single(r => (string?)r.Attribute("Type") == R.NamespaceName + "/officeDocument").SetAttributeValue("Target", bookPath);
            Override(bookPath, "sheet.main");
        }
        public void Rename()
        {
            var names = Originals.SelectMany(d => d.Descendants(S + "dataValidation")).Where(r => (string?)r.Attribute("type") == "list")
                .Select(r => r.Element(S + "formula1")?.Value ?? "").Distinct(StringComparer.Ordinal).ToDictionary(n => n, n => "", StringComparer.Ordinal);
            var i = 0;
            const string helperName = "Choices_x0041_O'Brien";
            foreach (var old in names.Keys.ToArray())
            {
                var alias = "List._x0041_.Choice" + (++i).ToString(CultureInfo.InvariantCulture); names[old] = alias;
                var definition = Book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == old); definition.SetAttributeValue("name", alias.Replace("_x0041_", "_x005F_x0041_", StringComparison.Ordinal));
                definition.Value = Encode("'" + helperName.Replace("'", "''", StringComparison.Ordinal) + "'" + definition.Value[definition.Value.LastIndexOf('!')..]);
            }
            HelperSheet.SetAttributeValue("name", helperName.Replace("_x0041_", "_x005F_x0041_", StringComparison.Ordinal));
            foreach (var rule in Originals.SelectMany(d => d.Descendants(S + "dataValidation")).Where(r => (string?)r.Attribute("type") == "list"))
            { var formula = rule.Element(S + "formula1"); if (formula is not null) { formula.Value = Encode(names[formula.Value]); } }
        }
        public void Horizontal()
        {
            var cells = Helper.Descendants(S + "c").ToArray();
            foreach (var definition in Book.Descendants(S + "definedName").Where(n => n.Value.Contains('!')))
            {
                var bang = definition.Value.LastIndexOf('!'); var range = definition.Value[(bang + 1)..].Split(':');
                definition.Value = definition.Value[..(bang + 1)] + "$" + Column(Coordinate(range[0]).Row) + "$1:$" + Column(Coordinate(range[^1]).Row) + "$1";
            }
            foreach (var cell in cells) { cell.SetAttributeValue("r", Column(Coordinate((string?)cell.Attribute("r") ?? "").Row) + "1"); }
            Helper.Root?.Element(S + "sheetData")?.ReplaceNodes(new XElement(S + "row", new XAttribute("r", "1"), cells));
        }
        public void SharedStrings()
        {
            var table = new XElement(S + "sst"); var items = new Dictionary<string, int>(StringComparer.Ordinal); var references = 0;
            foreach (var cell in Helper.Descendants(S + "c").Concat([Cell("A1")]).ToArray())
            {
                var value = Text(cell);
                if (!items.TryGetValue(value, out var index))
                {
                    index = items.Count; items.Add(value, index); var split = Math.Min(3, value.Length);
                    table.Add(new XElement(S + "si", Run(value[..split]), Run(value[split..])));
                }
                cell.SetAttributeValue("t", "s"); cell.ReplaceNodes(new XElement(S + "v", index.ToString(CultureInfo.InvariantCulture))); references++;
            }
            table.SetAttributeValue("count", references); table.SetAttributeValue("uniqueCount", items.Count); added.Add("xl/strings/live-choices.xml", new XDocument(table));
            relationships.Root?.Add(new XElement(P + "Relationship", new XAttribute("Id", "rIdSharedChoices"), new XAttribute("Type", R.NamespaceName + "/sharedStrings"), new XAttribute("Target", "strings/live-choices.xml")));
            Override("xl/strings/live-choices.xml", "sharedStrings");
            static XElement Run(string value) => new(S + "r", new XElement(S + "rPr", new XElement(S + "b")), new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Encode(value)));
        }
        public void SeparateUrl()
        {
            var rule = Originals[1].Descendants(S + "dataValidation").Single(); var definition = Definition(rule); var cells = Items(definition);
            var sheet = new XElement(S + "sheet", new XAttribute("name", "Separate URL choices"), new XAttribute("sheetId", "5"), new XAttribute("state", "hidden"), new XAttribute(R + "id", "rIdUrlChoices"));
            Book.Root?.Element(S + "sheets")?.Add(sheet); relationships.Root?.Add(new XElement(P + "Relationship", new XAttribute("Id", "rIdUrlChoices"), new XAttribute("Type", R.NamespaceName + "/worksheet"), new XAttribute("Target", "worksheets/url-choices.xml")));
            var copies = cells.Select(c => new XElement(c)).ToArray(); copies[0].SetAttributeValue("r", "C3"); copies[1].SetAttributeValue("r", "D3");
            added.Add("xl/worksheets/url-choices.xml", new XDocument(new XElement(S + "worksheet", new XElement(S + "sheetData", new XElement(S + "row", new XAttribute("r", "3"), copies)))));
            foreach (var cell in cells) { cell.Remove(); } definition.Value = "'Separate URL choices'!$C$3:$D$3"; Override("xl/worksheets/url-choices.xml", "worksheet");
        }
        public void Save()
        {
            Replace(bookPath, Book); Replace(relsPath, relationships); Replace(originalPath, Main); Replace(helperPath, Helper);
            foreach (var (part, document) in added) { Replace(part, document); } Replace("[Content_Types].xml", contentTypes); Replace("_rels/.rels", rootRelationships);
        }
        private XElement Relationship(XElement sheet) => relationships.Root?.Elements(P + "Relationship").Single(r => (string?)r.Attribute("Id") == (string?)sheet.Attribute(R + "id")) ?? throw new InvalidDataException("Missing worksheet relationship.");
        private string Target(XElement sheet) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + bookPath), (string?)Relationship(sheet).Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        private void Override(string part, string kind) => contentTypes.Root?.Add(new XElement(C + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml." + kind + "+xml")));
        private XDocument Read(string part) => SpreadsheetConversionTests.ReadXml(zip, part);
        private void Replace(string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
        private static (string Column, int Row) Coordinate(string address)
        { var value = address.Replace("$", "", StringComparison.Ordinal); var at = 0; while (at < value.Length && char.IsAsciiLetter(value[at])) { at++; } return (value[..at], int.Parse(value.AsSpan(at), CultureInfo.InvariantCulture)); }
        private static string Column(int index) { Span<char> text = stackalloc char[3]; var at = 3; while (index > 0) { text[--at] = (char)('A' + (index - 1) % 26); index = (index - 1) / 26; } return new string(text[at..]); }
        public void Dispose() => zip.Dispose();
    }
}
