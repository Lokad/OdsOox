using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class AverageCriteriaFixture() : SemanticFeatureFixture("average-criteria.ods.xml", "features/average-criteria-expectations.json", ["content", "calculations"]);

public sealed class AverageCriteriaIntentTests(AverageCriteriaFixture fixture) : IClassFixture<AverageCriteriaFixture>
{
    [Theory]
    [InlineData("blank")]
    [InlineData("blank-coercion")]
    [InlineData("logical")]
    [InlineData("text")]
    [InlineData("selected-error")]
    [InlineData("unselected-error")]
    [InlineData("criterion")]
    [InlineData("conjunction")]
    [InlineData("average-range")]
    [InlineData("array-kind")]
    [InlineData("array-binding")]
    [InlineData("live-sheet")]
    [InlineData("snapshot")]
    [InlineData("cache")]
    [InlineData("equivalent")]
    [InlineData("equivalent-average")]
    [InlineData("equivalent-bindings")]
    public Task CriteriaValuesCachesAndBindingsHaveIndependentChecks(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S;
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var address = mutation switch { "blank" or "blank-coercion" => "E13", "logical" => "D18", "text" => "E3", "selected-error" => "E8", "snapshot" or "unselected-error" or "cache" or "equivalent-average" or "equivalent-bindings" => "D1", _ => "E1" };
            var cell = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address);
            var formula = cell.Element(s + "f") ?? throw new InvalidDataException(); var before = formula.ToString();
            if (mutation == "cache") { cell.Element(s + "v")?.SetValue("0"); }
            else if (mutation == "array-kind") { formula.Attribute("t")?.Remove(); formula.Attribute("ref")?.Remove(); }
            else if (mutation == "array-binding") { formula.SetAttributeValue("ref", "E2"); }
            else if (mutation == "equivalent-bindings")
            {
                var previous = "_xlpm.OdsOox.Alias.seed";
                var aliases = new System.Text.StringBuilder("_xlfn.LET(" + previous + ",$A$1:$A$8,");
                for (var index = 0; index < 24; index++)
                {
                    var next = "_xlpm.OdsOox.Alias.value" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    aliases.Append(next).Append(",IF(TRUE(),").Append(previous).Append(',').Append(previous).Append("),"); previous = next;
                }
                formula.Value = aliases.Append(formula.Value.Replace("$A$1:$A$8", previous, StringComparison.Ordinal)).Append(')').ToString();
            }
            else { formula.Value = mutation switch
            {
                "blank" => formula.Value.Replace("ISNUMBER($C$9:$C$10)", "NOT(ISTEXT($C$9:$C$10))", StringComparison.Ordinal),
                "blank-coercion" => "AVERAGE(IF($A$9:$A$10=3,$C$9:$C$10,FALSE()))",
                "logical" => formula.Value.Replace("ISNUMBER($C$9:$C$12)*NOT(ISLOGICAL($C$9:$C$12))", "(ISNUMBER($C$9:$C$12)+ISLOGICAL($C$9:$C$12))", StringComparison.Ordinal),
                "text" => formula.Value.Replace("ISTEXT($C$1:$C$8)+ISLOGICAL($C$1:$C$8)", "ISLOGICAL($C$1:$C$8)", StringComparison.Ordinal),
                "selected-error" => "IFERROR(" + formula.Value + ",0)",
                "unselected-error" => formula.Value.Replace("*1),0))", "*1),$C$1:$C$8))", StringComparison.Ordinal),
                "criterion" => formula.Value.Replace("\"red\"", "\"blue\"", StringComparison.Ordinal),
                "conjunction" => formula.Value.Replace(")*(IFERROR(", ")+(IFERROR(", StringComparison.Ordinal),
                "average-range" or "live-sheet" => formula.Value.Replace("$C$1:$C$8", "$A$1:$A$8", StringComparison.Ordinal),
                "snapshot" => "AVERAGE(IF(ISNUMBER($A$1:$A$8)*NOT(ISBLANK($C$1:$C$8)),20,FALSE()))",
                "equivalent-average" => "AVERAGE(IF(IFERROR(((ISNUMBER($A$1:$A$8)+ISLOGICAL($A$1:$A$8))>0)*($A$1:$A$8*1=1),0),IF(ISBLANK($C$1:$C$8),FALSE(),$C$1:$C$8),FALSE()))",
                _ => "(" + formula.Value.Replace("_xlfn.LET(", "_xlfn.let(", StringComparison.Ordinal) + ")"
            }; }
            if (mutation != "cache") { Assert.NotEqual(before, formula.ToString()); }
            if (mutation == "live-sheet")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/live.xml", "worksheet", doc); }
            else { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path));
        if (mutation is "equivalent" or "equivalent-average" or "equivalent-bindings")
        { Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "calculations")); return; }
        Assert.Empty(ContentExpectations.Check(path, expected, mutation == "cache" ? "calculations" : "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, mutation == "cache" ? "content" : "calculations"));
        if (mutation == "snapshot")
        {
            // This wrong live formula returns the correct original number. Only operand edits expose it.
            var intent = JsonNode.Parse(File.ReadAllBytes(expected)) ?? throw new InvalidDataException();
            var cases = intent["spreadsheets"]?["calculations"]?["calculations"]?["cases"]?.AsArray() ?? throw new InvalidDataException();
            foreach (var item in cases) { item?.AsObject().Remove("probes"); }
            var originalOnly = Path.ChangeExtension(path, ".expectations.json");
            try { File.WriteAllText(originalOnly, intent.ToJsonString()); Assert.Empty(ContentExpectations.Check(path, originalOnly, "calculations")); }
            finally { File.Delete(originalOnly); }
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AverageCriteriaRefundAdmissionAndCancellation(bool cancel)
    {
        var prepared = await FeatureFixtureSource.CreateAsync("average-criteria.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }
}
