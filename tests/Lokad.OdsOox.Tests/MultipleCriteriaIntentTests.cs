using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class MultipleCriteriaFixture() : SemanticFeatureFixture("multiple-criteria.ods.xml", "features/multiple-criteria-expectations.json", ["content", "calculations"]);

public sealed class MultipleCriteriaIntentTests(MultipleCriteriaFixture fixture) : IClassFixture<MultipleCriteriaFixture>
{
    [Theory]
    [InlineData("conjunction")]
    [InlineData("second-range")]
    [InlineData("sum-range")]
    [InlineData("criterion")]
    [InlineData("snapshot")]
    [InlineData("array-kind")]
    [InlineData("array-binding")]
    [InlineData("live-sheet")]
    public Task ChangedCriteriaFailCalculationsWithUnchangedCaches(string mutation) => Mutate((zip, doc) =>
    {
        var formula = Cell(doc, mutation == "sum-range" ? "E1" : "D1").Element(SpreadsheetPrintTests.S + "f") ?? throw new InvalidDataException();
        var before = formula.ToString();
        if (mutation == "array-kind") { formula.Attribute("t")?.Remove(); formula.Attribute("ref")?.Remove(); }
        else if (mutation == "array-binding") { formula.SetAttributeValue("ref", "D2"); }
        else { formula.Value = mutation switch
        {
            "conjunction" => formula.Value.Replace(")*(", ")+(", StringComparison.Ordinal),
            "second-range" => formula.Value.Replace("$B$1:$B$8", "$A$1:$A$8", StringComparison.Ordinal),
            "sum-range" => formula.Value.Replace("$C$1:$C$8", "$A$1:$A$8", StringComparison.Ordinal),
            "criterion" => formula.Value.Replace("\"red\"", "\"blue\"", StringComparison.Ordinal),
            "snapshot" => "SUMPRODUCT(1+0*$A$1:$A$8+0*$B$1:$B$8)",
            _ => formula.Value.Replace("$B$1:$B$8", "'Absent'!$B$1:$B$8", StringComparison.Ordinal)
        }; }
        Assert.NotEqual(before, formula.ToString());
        if (mutation == "live-sheet")
        { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/live.xml", "worksheet", doc); }
    }, "calculations", "content", mutation == "live-sheet");

    [Fact]
    public Task ChangedCacheFailsContentWhileCalculationsPass()
        => Mutate((_, doc) => Cell(doc, "D1").Element(SpreadsheetPrintTests.S + "v")?.SetValue("0"), "content", "calculations", false);

    [Fact]
    public Task EquivalentGroupingAndFunctionCasePassBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            foreach (var formula in doc.Descendants(SpreadsheetPrintTests.S + "f").Where(f => f.Value.StartsWith("SUMPRODUCT(", StringComparison.Ordinal)))
            { formula.Value = "sumproduct((" + formula.Value[11..^1] + "))"; }
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "calculations"));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultipleCriteriaRefundAdmissionAndCancellation(bool cancel)
    {
        var prepared = await FeatureFixtureSource.CreateAsync("multiple-criteria.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, SpreadsheetConversionTests.Convert, cancel, 32 * 1024 * 1024);
    }

    private Task Mutate(Action<ZipArchive, XDocument> change, string fails, string passes, bool redirected)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml";
                var doc = SpreadsheetConversionTests.ReadXml(zip, part); change(zip, doc);
                if (!redirected) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); doc.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, passes));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, fails));
        });

    private static XElement Cell(XDocument doc, string address)
        => doc.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == address);
}
