using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationIntentTests(SpreadsheetValidationIntentFixture fixture) : IClassFixture<SpreadsheetValidationIntentFixture>
{
    [Fact]
    public async Task AuthoredRulesMessagesBindingsAndExistingInvalidValuesAreIndependent()
    { await fixture.WithCopyAsync((path, expectations) => Assert.Empty(ContentExpectations.Check(path, expectations, "validation"))); }

    [Theory]
    [InlineData("type")]
    [InlineData("operator")]
    [InlineData("first")]
    [InlineData("precision")]
    [InlineData("second")]
    [InlineData("blank")]
    [InlineData("prompt-flag")]
    [InlineData("error-flag")]
    [InlineData("error-style")]
    [InlineData("prompt-title")]
    [InlineData("prompt")]
    [InlineData("error")]
    [InlineData("range")]
    [InlineData("missing")]
    [InlineData("extra")]
    [InlineData("overlap")]
    [InlineData("live-target")]
    public async Task SchemaValidChangesFailIndependentLiveValidationIntent(string mutation)
    {
        await fixture.WithCopyAsync((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetValidationTests.S;
                var doc = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                var first = doc.Descendants(s + "dataValidation").First();
                switch (mutation)
                {
                    case "type": first.SetAttributeValue("type", "decimal"); break;
                    case "operator": first.SetAttributeValue("operator", "notBetween"); break;
                    case "first": first.Element(s + "formula1")?.SetValue("2"); break;
                    case "precision": first.Element(s + "formula1")?.SetValue("1.00000000000000000000000000000000000001"); break;
                    case "second": first.Element(s + "formula2")?.SetValue("11"); break;
                    case "blank": first.SetAttributeValue("allowBlank", "1"); break;
                    case "prompt-flag": first.SetAttributeValue("showInputMessage", "0"); break;
                    case "error-flag": first.SetAttributeValue("showErrorMessage", "0"); break;
                    case "error-style": first.SetAttributeValue("errorStyle", "warning"); break;
                    case "prompt-title": first.SetAttributeValue("promptTitle", "Quantity _x0041_"); break;
                    case "prompt": first.SetAttributeValue("prompt", "Changed"); break;
                    case "error": first.SetAttributeValue("error", "Changed"); break;
                    case "range": first.SetAttributeValue("sqref", "D6"); break;
                    case "missing": first.Remove(); break;
                    case "extra": var extra = new XElement(first); extra.SetAttributeValue("sqref", "D6"); first.AddAfterSelf(extra); break;
                    case "overlap": first.AddAfterSelf(new XElement(first)); break;
                    case "live-target":
                        var rels = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                        rels.Root?.Elements().First(e => (string?)e.Attribute("Target") == "worksheets/sheet1.xml").SetAttributeValue("Target", "worksheets/sheet2.xml");
                        Replace("xl/_rels/workbook.xml.rels", rels); break;
                }
                doc.Descendants(s + "dataValidations").Single().SetAttributeValue("count", doc.Descendants(s + "dataValidation").Count());
                Replace("xl/worksheets/sheet1.xml", doc);
                void Replace(string part, XDocument xml)
                { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ValidationExpectations.Check(path, Intent(expectations)));
        });
    }

    [Fact]
    public async Task EquivalentRectangleSplittingNumericSpellingsFlagsAndOrderingPreserveIntent()
    {
        await fixture.WithCopyAsync((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetValidationTests.S;
                var doc = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                var container = doc.Descendants(s + "dataValidations").Single();
                var region = container.Elements().Single(e => (string?)e.Attribute("sqref") == "A2:B4");
                var copy = new XElement(region); region.SetAttributeValue("sqref", "$A$2:$B$3"); copy.SetAttributeValue("sqref", "B4 A4"); region.AddAfterSelf(copy);
                var rebased = Assert.Single(copy.Elements(s + "formula1")); rebased.Value = rebased.Value.Replace("ISBLANK(A2)", "ISBLANK(B4)", StringComparison.Ordinal);
                foreach (var rule in container.Elements())
                {
                    foreach (var attribute in rule.Attributes().Where(a => a.Name.LocalName is "allowBlank" or "showInputMessage" or "showErrorMessage"))
                    { attribute.Value = attribute.Value == "1" ? "true" : "false"; }
                    if (rule.Element(s + "formula1") is { } first && ValidationTestFormula.Body(first.Value) == "1")
                    { first.Value = ValidationTestFormula.WithBody(first.Value, "+1.000"); rule.Element(s + "formula2")?.SetValue("1E1"); }
                }
                var reversed = container.Elements().Reverse().ToArray(); container.ReplaceNodes(reversed); container.SetAttributeValue("count", reversed.Length);
                zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); doc.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expectations, "validation"));
        });
    }

    private static System.Text.Json.JsonElement Intent(string path)
    { using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path)); return json.RootElement.GetProperty("spreadsheets").GetProperty("validation").Clone(); }
}
