using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConditionalIntentTests
{
    private static readonly XNamespace S = SpreadsheetConditionalTests.S;

    [Fact]
    public async Task AuthoredRangesPredicatesFormattingAndAllCellDataPassIndependentIntent()
    { await WithFixture((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "conditional"))); }

    [Theory]
    [InlineData("operator")]
    [InlineData("precision")]
    [InlineData("second")]
    [InlineData("priority")]
    [InlineData("stop")]
    [InlineData("target")]
    [InlineData("missing")]
    [InlineData("extra-range")]
    [InlineData("default-range")]
    [InlineData("cell-mask")]
    [InlineData("row-mask")]
    [InlineData("font")]
    [InlineData("fill")]
    [InlineData("border")]
    [InlineData("number-format")]
    [InlineData("base-style")]
    [InlineData("formula")]
    [InlineData("cache")]
    [InlineData("text")]
    [InlineData("blank-value")]
    [InlineData("live-styles")]
    [InlineData("live-sheet")]
    public async Task ValidSchemaMutationsFailIndependentConditionalIntent(string mutation)
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var sheet = Read(zip, "xl/worksheets/sheet1.xml"); var second = Read(zip, "xl/worksheets/sheet2.xml"); var styles = Read(zip, "xl/styles.xml");
                var binding = sheet.Descendants(S + "conditionalFormatting").First(); var rules = binding.Elements(S + "cfRule").ToArray(); var format = styles.Descendants(S + "dxf").First();
                var cells = sheet.Descendants(S + "c").ToDictionary(n => (string?)n.Attribute("r") ?? "");
                switch (mutation)
                {
                    case "operator": rules[0].SetAttributeValue("operator", "lessThan"); break;
                    case "precision": rules[0].Element(S + "formula")?.SetValue("10"); break;
                    case "second": rules[2].Elements(S + "formula").Last().SetValue(".1"); break;
                    case "priority": var first = (string?)rules[0].Attribute("priority"); rules[0].SetAttributeValue("priority", (string?)rules[^1].Attribute("priority")); rules[^1].SetAttributeValue("priority", first); break;
                    case "stop": rules[2].SetAttributeValue("stopIfTrue", "false"); break;
                    case "target": rules[0].SetAttributeValue("dxfId", "1"); break;
                    case "missing": binding.Remove(); break;
                    case "extra-range": binding.SetAttributeValue("sqref", "A2:E2"); break;
                    case "default-range": second.Descendants(S + "conditionalFormatting").Single(n => (string?)n.Attribute("sqref") == "A1:A1048576").SetAttributeValue("sqref", "A1:A6"); break;
                    case "cell-mask": second.Descendants(S + "conditionalFormatting").Single(n => (string?)n.Attribute("sqref") == "A2").Remove(); break;
                    case "row-mask": second.Descendants(S + "conditionalFormatting").Single(n => (string?)n.Attribute("sqref") == "A1:XFD1").Remove(); break;
                    case "font": format.Descendants(S + "b").Single().SetAttributeValue("val", "0"); break;
                    case "fill": format.Descendants(S + "fgColor").Single().SetAttributeValue("rgb", "FF0000FF"); break;
                    case "border": format.Element(S + "border")?.Element(S + "left")?.Element(S + "color")?.SetAttributeValue("rgb", "FF112233"); break;
                    case "number-format": format.Element(S + "numFmt")?.SetAttributeValue("numFmtId", "0"); format.Element(S + "numFmt")?.SetAttributeValue("formatCode", "General"); break;
                    case "base-style": cells["A2"].SetAttributeValue("s", "0"); break;
                    case "formula": cells["D2"].Element(S + "f")?.SetValue("3+5"); break;
                    case "cache": cells["D2"].Element(S + "v")?.SetValue("8"); break;
                    case "text": cells["A1"].Descendants(S + "t").Single().SetValue("lost"); break;
                    case "blank-value": cells["C3"].Add(new XElement(S + "v", "123")); break;
                    case "live-styles":
                        format.Descendants(S + "color").First().SetAttributeValue("rgb", "FF112233");
                        Retarget(zip, "styles", "activeStyles.xml", "xl/styles.xml", "xl/activeStyles.xml", styles);
                        styles = Read(zip, "xl/styles.xml"); break;
                    case "live-sheet":
                        sheet.Descendants(S + "conditionalFormatting").Remove();
                        Retarget(zip, "worksheet", "worksheets/active.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/active.xml", sheet);
                        sheet = Read(zip, "xl/worksheets/sheet1.xml"); break;
                }
                Replace(zip, "xl/worksheets/sheet1.xml", sheet); Replace(zip, "xl/worksheets/sheet2.xml", second); Replace(zip, "xl/styles.xml", styles);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ConditionalExpectations.Check(path, Intent(expectations)));
        });
    }

    [Fact]
    public async Task EquivalentSplitsPrioritiesBooleanSpellingsAndFormatIndexesPreserveIntent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var first = Read(zip, "xl/worksheets/sheet1.xml"); var second = Read(zip, "xl/worksheets/sheet2.xml"); var styles = Read(zip, "xl/styles.xml");
                var original = first.Descendants(S + "conditionalFormatting").First(); var split = new XElement(original);
                original.SetAttributeValue("sqref", "$A$2:$B$2"); split.SetAttributeValue("sqref", "C2 D2");
                foreach (var rule in split.Elements(S + "cfRule")) { rule.SetAttributeValue("priority", int.Parse(rule.Attribute("priority")?.Value ?? "0", System.Globalization.CultureInfo.InvariantCulture) + 100); }
                original.AddAfterSelf(split);
                var container = styles.Root?.Element(S + "dxfs") ?? throw new InvalidDataException("Missing differential formats.");
                var reversed = container.Elements().Reverse().ToArray(); container.ReplaceNodes(reversed);
                foreach (var sheet in new[] { first, second })
                {
                    foreach (var rule in sheet.Descendants(S + "cfRule"))
                    {
                        rule.SetAttributeValue("priority", 3 + 7 * int.Parse(rule.Attribute("priority")?.Value ?? "0", System.Globalization.CultureInfo.InvariantCulture));
                        rule.SetAttributeValue("stopIfTrue", "true");
                        if (rule.Attribute("dxfId") is { } id) { id.Value = (reversed.Length - 1 - int.Parse(id.Value, System.Globalization.CultureInfo.InvariantCulture)).ToString(System.Globalization.CultureInfo.InvariantCulture); }
                        foreach (var formula in rule.Elements(S + "formula"))
                        {
                            if (formula.Value == "+10.000000000000000001") { formula.Value = "10000000000000000001E-18"; }
                            else if (formula.Value == "TRUE") { formula.Value = "TRUE()"; }
                        }
                    }
                    var bindings = sheet.Root?.Elements(S + "conditionalFormatting").Reverse().ToArray() ?? [];
                    sheet.Root?.Elements(S + "conditionalFormatting").Remove(); sheet.Root?.Add(bindings);
                }
                foreach (var color in styles.Descendants().Attributes("rgb")) { color.Value = color.Value.ToLowerInvariant(); }
                Replace(zip, "xl/worksheets/sheet1.xml", first); Replace(zip, "xl/worksheets/sheet2.xml", second); Replace(zip, "xl/styles.xml", styles);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "conditional"));
        });
    }

    [Fact]
    public async Task LiveAlternateStylesAndWorksheetPassWithObsoleteCanonicalPartsPresent()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                Retarget(zip, "styles", "activeStyles.xml", "xl/styles.xml", "xl/activeStyles.xml", Read(zip, "xl/styles.xml"));
                Retarget(zip, "worksheet", "worksheets/active.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/active.xml", Read(zip, "xl/worksheets/sheet1.xml"));
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "conditional"));
        });
    }

    [Fact]
    public async Task ADisjointSingleRuleDoesNotNeedAStopFlagToPreserveSelection()
    {
        await WithFixture((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var sheet = Read(zip, "xl/worksheets/sheet1.xml");
                sheet.Descendants(S + "conditionalFormatting").Single(n => (string?)n.Attribute("sqref") == "A3:B3").Element(S + "cfRule")?.SetAttributeValue("stopIfTrue", null);
                Replace(zip, "xl/worksheets/sheet1.xml", sheet);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "conditional"));
        });
    }

    private static JsonElement Intent(string path)
    { using var json = JsonDocument.Parse(File.ReadAllBytes(path)); return json.RootElement.GetProperty("spreadsheets").GetProperty("conditional").Clone(); }
    private static XDocument Read(ZipArchive zip, string part) => SpreadsheetConversionTests.ReadXml(zip, part);
    private static void Replace(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static void Retarget(ZipArchive zip, string type, string target, string original, string replacement, XDocument payload)
    {
        var rels = Read(zip, "xl/_rels/workbook.xml.rels");
        rels.Root?.Elements().Single(n => ((string?)n.Attribute("Type"))?.EndsWith("/" + type, StringComparison.Ordinal) == true && (string?)n.Attribute("Target") == original[3..]).SetAttributeValue("Target", target);
        Replace(zip, "xl/_rels/workbook.xml.rels", rels); Replace(zip, replacement, payload);
        var types = Read(zip, "[Content_Types].xml"); var content = new XElement(types.Root?.Elements().Single(n => (string?)n.Attribute("PartName") == "/" + original) ?? throw new InvalidDataException("Missing original content type."));
        content.SetAttributeValue("PartName", "/" + replacement); types.Root?.Add(content); Replace(zip, "[Content_Types].xml", types);
    }
    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "conditional.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target)); verify(target, Path.Combine(fixtures, "expectations.json"));
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}
