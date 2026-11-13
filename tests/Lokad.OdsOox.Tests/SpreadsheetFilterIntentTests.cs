using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetFilterIntentTests
{
    [Fact]
    public async Task AuthoredCriteriaControlsNamesVisibilityAndDataPassIndependentIntent()
    { await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "filters"))); }

    [Theory]
    [InlineData("area")]
    [InlineData("field")]
    [InlineData("operator")]
    [InlineData("precision")]
    [InlineData("upper-bound")]
    [InlineData("join")]
    [InlineData("pattern")]
    [InlineData("selection")]
    [InlineData("extra-selection")]
    [InlineData("blank")]
    [InlineData("mode")]
    [InlineData("button")]
    [InlineData("quiet-button")]
    [InlineData("filtered-row")]
    [InlineData("manual-row")]
    [InlineData("reapply")]
    [InlineData("value")]
    [InlineData("cache")]
    [InlineData("formula")]
    [InlineData("name")]
    [InlineData("live-target")]
    public async Task SchemaValidFilterAndSavedStateMutationsFailIndependentLiveIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetFilterTests.S; var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                var filter = sheet.Descendants(s + "autoFilter").Single(); var fields = filter.Elements(s + "filterColumn").ToArray();
                var numeric = fields[1].Element(s + "customFilters"); var quiet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
                switch (mutation)
                {
                    case "area": filter.SetAttributeValue("ref", "A1:D7"); break;
                    case "field": fields[0].SetAttributeValue("colId", "2"); fields[2].SetAttributeValue("colId", "0"); break;
                    case "operator": numeric?.Elements().First().SetAttributeValue("operator", "greaterThan"); break;
                    case "precision": numeric?.Elements().First().SetAttributeValue("val", "10.0000000000000000000000000000000000001"); break;
                    case "upper-bound": numeric?.Elements().Last().SetAttributeValue("val", "31"); break;
                    case "join": numeric?.SetAttributeValue("and", "0"); break;
                    case "pattern": fields[2].Descendants(s + "customFilter").Single().SetAttributeValue("val", "*~~*~?*"); break;
                    case "selection": fields[0].Descendants(s + "filter").First().SetAttributeValue("val", "Green"); break;
                    case "extra-selection": fields[0].Element(s + "filters")?.Add(new XElement(s + "filter", new XAttribute("val", "Green"))); break;
                    case "blank": fields[0].Element(s + "filters")?.SetAttributeValue("blank", "1"); break;
                    case "mode": sheet.Root?.Element(s + "sheetPr")?.SetAttributeValue("filterMode", "0"); break;
                    case "button": fields[0].SetAttributeValue("hiddenButton", "1"); break;
                    case "quiet-button": quiet.Descendants(s + "filterColumn").First().SetAttributeValue("hiddenButton", "0"); break;
                    case "filtered-row": Row(3).SetAttributeValue("hidden", "0"); break;
                    case "manual-row": Row(6).SetAttributeValue("hidden", "0"); break;
                    case "reapply": Row(4).SetAttributeValue("hidden", "1"); break;
                    case "value": sheet.Descendants(s + "c").Single(e => (string?)e.Attribute("r") == "B4").Element(s + "v")?.SetValue("25"); break;
                    case "cache":
                        quiet.Descendants(s + "c").Single(e => (string?)e.Attribute("r") == "B6").Element(s + "v")?.SetValue("-1");
                        quiet.Descendants(s + "autoFilter").Single().Remove(); break;
                    case "formula": quiet.Descendants(s + "f").Single().Value = "1-2"; break;
                    case "name":
                        var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml"); book.Descendants(s + "definedName").First().SetAttributeValue("name", "Changed");
                        Replace(zip, "xl/workbook.xml", book); break;
                    case "live-target":
                        var rels = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                        rels.Root?.Elements().First(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/sheet2.xml");
                        Replace(zip, "xl/_rels/workbook.xml.rels", rels); break;
                }
                Replace(zip, "xl/worksheets/sheet1.xml", sheet); Replace(zip, "xl/worksheets/sheet2.xml", quiet);
                XElement Row(int row) => sheet.Descendants(s + "row").Single(e => (string?)e.Attribute("r") == row.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            Assert.Empty(TargetValidation.Validate(path)); var differences = ContentExpectations.Check(path, expectations, "filters"); Assert.NotEmpty(differences);
            if (mutation == "cache") { Assert.Contains("Filtered cell value differs.", differences); }
        });
    }

    [Fact]
    public async Task EquivalentOrderingNumericFlagsAndCaseInsensitiveSelectionDisjunctionPass()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetFilterTests.S; var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                var filter = sheet.Descendants(s + "autoFilter").Single(); var fields = filter.Elements().ToArray();
                fields[0].ReplaceNodes(new XElement(s + "customFilters", new XAttribute("and", "false"),
                    new XElement(s + "customFilter", new XAttribute("val", "red")), new XElement(s + "customFilter", new XAttribute("operator", "equal"), new XAttribute("val", "BLUE"))));
                var numeric = fields[1].Element(s + "customFilters"); numeric?.SetAttributeValue("and", "true");
                numeric?.Elements().First().SetAttributeValue("val", "+1E1"); numeric?.Elements().Last().SetAttributeValue("val", "30.000");
                if (numeric is not null) { numeric.ReplaceNodes(numeric.Elements().Reverse().ToArray()); }
                filter.SetAttributeValue("ref", "$A$1:$D$8"); filter.ReplaceNodes(fields.Reverse());
                sheet.Root?.Element(s + "sheetPr")?.SetAttributeValue("filterMode", "true");
                foreach (var row in sheet.Descendants(s + "row").Where(e => (string?)e.Attribute("hidden") == "1")) { row.SetAttributeValue("hidden", "true"); }
                Replace(zip, "xl/worksheets/sheet1.xml", sheet);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "filters"));

        });
    }

    [Fact]
    public async Task SharedStringsAndAnAlternateLiveWorksheetPreserveFilterIntent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetFilterTests.S;
                XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships"; XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types";
                var strings = new XElement(s + "sst"); var count = 0;
                var rels = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                for (var index = 1; index <= 3; index++)
                {
                    var part = "xl/worksheets/sheet" + index + ".xml"; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
                    foreach (var cell in sheet.Descendants(s + "c").Where(e => (string?)e.Attribute("t") == "inlineStr"))
                    {
                        var text = cell.Element(s + "is"); strings.Add(new XElement(s + "si", text?.Elements())); text?.Remove();
                        cell.SetAttributeValue("t", "s"); cell.Add(new XElement(s + "v", count++));
                    }
                    // The fixture's static named areas can also use native table identities.
                    // This does not assert equivalence for formulas referring to table names.
                    var names = new[] { "SalesData", "QuietData", "ChooseData" };
                    string[][] headers = [["Name", "Amount", "Tag", "Code"], ["Counter", "State"], ["Item", "Count"]];
                    var filter = sheet.Root?.Element(s + "autoFilter") ?? throw new InvalidDataException("Missing filter.");
                    var table = new XElement(s + "table", new XAttribute("id", index), new XAttribute("name", names[index - 1]),
                        new XAttribute("displayName", names[index - 1]), new XAttribute("ref", (string?)filter.Attribute("ref") ?? ""), new XElement(filter),
                        new XElement(s + "tableColumns", new XAttribute("count", headers[index - 1].Length), headers[index - 1].Select((header, number) =>
                            new XElement(s + "tableColumn", new XAttribute("id", number + 1), new XAttribute("name", header)))));
                    filter.Remove(); sheet.Root?.Add(new XElement(s + "tableParts", new XAttribute("count", "1"), new XElement(s + "tablePart", new XAttribute(XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"), "rIdTable"))));
                    Replace(zip, "xl/tables/table" + index + ".xml", new XDocument(table));
                    Replace(zip, "xl/worksheets/_rels/sheet" + index + ".xml.rels", new XDocument(new XElement(p + "Relationships",
                        new XElement(p + "Relationship", new XAttribute("Id", "rIdTable"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table"), new XAttribute("Target", "../tables/table" + index + ".xml")))));
                    types.Root?.Add(new XElement(c + "Override", new XAttribute("PartName", "/xl/tables/table" + index + ".xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml")));
                    Replace(zip, part, sheet);
                    if (index == 1)
                    {
                        Replace(zip, "xl/worksheets/live.xml", new XDocument(sheet));
                        Replace(zip, "xl/worksheets/_rels/live.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/_rels/sheet1.xml.rels"));
                    }
                }
                Replace(zip, "xl/sharedStrings.xml", new XDocument(strings));
                rels.Root?.Add(new XElement(p + "Relationship", new XAttribute("Id", "rIdStrings"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings"), new XAttribute("Target", "sharedStrings.xml")));
                rels.Root?.Elements().First(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/live.xml");
                Replace(zip, "xl/_rels/workbook.xml.rels", rels);
                types.Root?.Add(new XElement(c + "Override", new XAttribute("PartName", "/xl/sharedStrings.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml")),
                    new XElement(c + "Override", new XAttribute("PartName", "/xl/worksheets/live.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
                Replace(zip, "[Content_Types].xml", types);
                var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml"); book.Root?.Element(s + "definedNames")?.Remove(); Replace(zip, "xl/workbook.xml", book);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "filters"));
            var equivalent = File.ReadAllBytes(path);
            foreach (var mutation in new[] { "table-name", "table-bounds", "table-header", "table-target" })
            {
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    var s = SpreadsheetFilterTests.S; var table = SpreadsheetConversionTests.ReadXml(zip, "xl/tables/table1.xml");
                    if (mutation == "table-name") { table.Root?.SetAttributeValue("name", "Changed"); table.Root?.SetAttributeValue("displayName", "Changed"); }
                    else if (mutation == "table-bounds") { table.Root?.SetAttributeValue("ref", "A1:D7"); table.Root?.Element(s + "autoFilter")?.SetAttributeValue("ref", "A1:D7"); }
                    else if (mutation == "table-header") { table.Descendants(s + "tableColumn").First().SetAttributeValue("name", "Changed"); }
                    else
                    {
                        table.Root?.SetAttributeValue("name", "Changed"); table.Root?.SetAttributeValue("displayName", "Changed");
                        Replace(zip, "xl/tables/live.xml", table);
                        var rels = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/_rels/live.xml.rels"); rels.Root?.Elements().Single().SetAttributeValue("Target", "../tables/live.xml");
                        Replace(zip, "xl/worksheets/_rels/live.xml.rels", rels);
                        var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                        types.Root?.Add(new XElement(XName.Get("Override", "http://schemas.openxmlformats.org/package/2006/content-types"), new XAttribute("PartName", "/xl/tables/live.xml"),
                            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml")));
                        Replace(zip, "[Content_Types].xml", types);
                    }
                    if (mutation != "table-target") { Replace(zip, "xl/tables/table1.xml", table); }
                }
                Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expectations, "filters"));
                File.WriteAllBytes(path, equivalent);
            }
        });
    }

    private static void Replace(ZipArchive zip, string part, XDocument document)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "filters.ods.xml"), source); using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            verify(target, Path.Combine(fixtures, "expectations.json"));
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}
