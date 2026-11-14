using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationDefaultBaseIntentTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public Task AuthoredDefaultBasesRetainCallerCoordinatesFirstSheetLookupAndOriginalCells()
        => WithFixture((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "validation-default-base")));

    [Theory]
    [InlineData("caller-snapshot")]
    [InlineData("cross-offset")]
    [InlineData("relative-sheet")]
    [InlineData("lookup-scope")]
    [InlineData("source-cache")]
    [InlineData("source-empty")]
    public Task ValidSchemaChangesToDefaultBaseMeaningFailIndependentIntent(string mutation)
        => WithFixture((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                XDocument Read(string part) { using var input = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing authored package part.")).Open(); return XDocument.Load(input); }
                var book = Read("xl/workbook.xml"); var sheet = Read("xl/worksheets/sheet2.xml");
                XElement Source(string address)
                {
                    var formula = sheet.Descendants(S + "dataValidation").Single(n => (string?)n.Attribute("sqref") == address).Elements(S + "formula1").Single().Value;
                    return book.Descendants(S + "definedName").Single(n => (string?)n.Attribute("name") == formula[(formula.LastIndexOf('!') + 1)..]);
                }
                XElement Cell(string address) => sheet.Descendants(S + "c").Single(n => (string?)n.Attribute("r") == address);
                switch (mutation)
                {
                    case "caller-snapshot": Source("D3").Value = "'Choices O''Brien'!$E$4:$E$6"; break;
                    case "cross-offset": Source("D4").Value = Source("D4").Value.Replace("+1", "+2", StringComparison.Ordinal); break;
                    case "relative-sheet": Source("F5").Value = "'Choices O''Brien'!$G$6:$G$8"; break;
                    case "lookup-scope": Source("D7").SetAttributeValue("localSheetId", "1"); break;
                    case "source-cache": Cell("J2").Elements(S + "v").Single().Value = "7"; break;
                    case "source-empty": Cell("J1").RemoveNodes(); Cell("J1").Attributes("t").Single().Remove(); break;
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

    private static async Task WithFixture(Action<string, string> verify)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ods"); var target = Path.ChangeExtension(source, ".xlsx");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "validation-default-base.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source)); using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
            var expected = Path.Combine(fixtures, "expectations.json"); Assert.Empty(ContentExpectations.Check(target, expected, "validation-default-base")); verify(target, expected);
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}
