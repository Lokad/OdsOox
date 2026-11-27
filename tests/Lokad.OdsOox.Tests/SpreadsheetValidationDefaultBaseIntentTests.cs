using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationDefaultBaseIntentTests(SpreadsheetValidationDefaultBaseIntentFixture fixture) : IClassFixture<SpreadsheetValidationDefaultBaseIntentFixture>
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public Task AuthoredDefaultBasesRetainCallerCoordinatesFirstSheetLookupAndOriginalCells()
        => fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "validation-default-base")));

    [Theory]
    [InlineData("caller-snapshot")]
    [InlineData("cross-offset")]
    [InlineData("relative-sheet")]
    [InlineData("lookup-scope")]
    [InlineData("source-cache")]
    [InlineData("source-empty")]
    [InlineData("uncovered-error")]
    [InlineData("projection-sheet-index")]
    public Task ValidSchemaChangesToDefaultBaseMeaningFailIndependentIntent(string mutation)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                XDocument Read(string part) { using var input = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing authored package part.")).Open(); return XDocument.Load(input); }
                var book = Read("xl/workbook.xml"); var sheet = Read("xl/worksheets/sheet2.xml");
                XElement Formula(string address) => sheet.Descendants(S + "dataValidation").Single(n => (string?)n.Attribute("sqref") == address)
                    .Elements(S + "formula1").Single();
                XElement Source(string address)
                {
                    var formula = Formula(address).Value;
                    return book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == formula[(formula.LastIndexOf('!') + 1)..]);
                }
                XElement Cell(string address) => sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == address);
                switch (mutation)
                {
                    case "caller-snapshot": Formula("D3").Value = "'Choices O''Brien'!$E$4:$E$6"; break;
                    case "cross-offset": Formula("D4").Value = "'Choices O''Brien'!E6:E8"; break;
                    case "relative-sheet": Formula("F5").Value = "'Choices O''Brien'!$G$6:$G$8"; break;
                    case "lookup-scope": Source("D7").SetAttributeValue("localSheetId", "1"); break;
                    case "source-cache": Cell("J2").Elements(S + "v").Single().Value = "7"; break;
                    case "source-empty": Cell("J1").RemoveNodes(); Cell("J1").Attributes("t").Single().Remove(); break;
                    case "uncovered-error":
                        const string projectionPart = "xl/worksheets/sheet3.xml";
                        var projection = Read(projectionPart);
                        projection.Descendants(S + "c").Single(n => (string?)n.Attribute("t") == "e").Element(S + "v")!.Value = "#REF!";
                        Save(projectionPart, projection);
                        break;
                    case "projection-sheet-index":
                        const string lookupPart = "xl/worksheets/sheet4.xml";
                        var lookup = Read(lookupPart);
                        foreach (var source in lookup.Descendants(S + "f")) { source.Value = "_xlfn.SHEET('Choices O''Brien'!$A$1)"; }
                        Save(lookupPart, lookup);
                        break;
                    default: throw new ArgumentException(mutation);
                }
                Save("xl/workbook.xml", book); Save("xl/worksheets/sheet2.xml", sheet);
                void Save(string part, XDocument document)
                {
                    (zip.GetEntry(part) ?? throw new InvalidDataException("Missing authored package part.")).Delete(); using var output = zip.CreateEntry(part).Open(); document.Save(output);
                }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "validation-default-base"));
        });
}
