using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CriteriaExtremaFixture() : SemanticFeatureFixture("criteria-extrema.ods.xml",
    "features/criteria-extrema-expectations.json", ["content", "calculations"]);

public sealed class CriteriaExtremaIntentTests(CriteriaExtremaFixture fixture) : IClassFixture<CriteriaExtremaFixture>
{
    [Theory]
    [InlineData("F1", "MIN(", "MAX(")]
    [InlineData("G2", "+ISBLANK($B$1:$B$19)", "")]
    [InlineData("F3", "ISTEXT($B$1:$B$19)", "ISTEXT($B$1:$B$19)+ISLOGICAL($B$1:$B$19)")]
    [InlineData("G9", "),\"\"))", "),$B$1:$B$19))")]
    public Task LiveCriteriaExtremaRejectWrongSelectionsWithOriginalCaches(string address, string original, string replacement)
        => fixture.WithCopyAsync((path, expected) =>
        {
            EditCell(path, address, (cell, s) =>
            {
                var formula = Assert.IsType<XElement>(cell.Element(s + "f"));
                Assert.Contains(original, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(original, replacement, StringComparison.Ordinal);
            });
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "calculations"));
        });

    [Fact]
    public Task ChangedSavedValueFailsContentIndependentlyOfCalculation() => fixture.WithCopyAsync((path, expected) =>
    {
        EditCell(path, "G4", (cell, s) => Assert.IsType<XElement>(cell.Element(s + "v")).Value = "1");
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "calculations"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void EditCell(string path, string address, Action<XElement, XNamespace> edit)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        const string worksheet = "xl/worksheets/sheet1.xml";
        var doc = SpreadsheetConversionTests.ReadXml(zip, worksheet);
        var s = SpreadsheetPrintTests.S;
        var cell = doc.Descendants(s + "c").Single(x => (string?)x.Attribute("r") == address);
        edit(cell, s);
        zip.GetEntry(worksheet)?.Delete();
        using var stream = zip.CreateEntry(worksheet).Open();
        doc.Save(stream);
    }
}
