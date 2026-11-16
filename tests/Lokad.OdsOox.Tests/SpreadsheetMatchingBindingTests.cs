using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class MatchingBindingFixture : IAsyncLifetime
{
    private byte[] input = [];
    private byte[] output = [];
    public byte[] CopyInput() => input.ToArray();
    public byte[] CopyOutput() => output.ToArray();
    public async Task InitializeAsync() => (input, output) = await FeatureFixtureSource.CreateAsync("single-lookups.ods.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class SpreadsheetMatchingBindingTests(MatchingBindingFixture fixture) : IClassFixture<MatchingBindingFixture>
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/single-lookups-expectations.json");

    [Fact]
    public Task TypedOperandsCachesAndOneCellCalculationsHaveIndependentIntent() => SpreadsheetOutputAssertions.Inspect(fixture.CopyOutput(), path =>
    {
        foreach (var intent in new[] { "single-content", "single-calculation", "horizontal-content", "horizontal-calculation" })
        { Assert.Empty(ContentExpectations.Check(path, Expectations, intent)); }
    });

    [Theory]
    [InlineData("computed-vector")]
    [InlineData("no-match")]
    [InlineData("result-column")]
    [InlineData("error-mask")]
    public async Task OneCellSemanticsRejectSchemaValidChangesWithUnchangedCaches(string mutation)
    {
        var bytes = fixture.CopyOutput(); using var stream = new MemoryStream(bytes.Length * 2); stream.Write(bytes);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var address = mutation == "result-column" ? "D1" : mutation == "error-mask" ? "D6" : "C1";
            var f = Assert.IsType<XElement>(xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == address).Element(S + "f"));
            var original = f.Value;
            f.Value = mutation switch
            {
                "computed-vector" => "MATCH(1,IFERROR((ISNUMBER(A1)+ISLOGICAL(A1))*(A1*1=25),0),0)",
                "no-match" => original.Replace(",1,NA())", ",1,0)", StringComparison.Ordinal),
                "result-column" => original[..^2] + "1)",
                _ => "IFERROR(" + original + ",0)"
            };
            Assert.NotEqual(original, f.Value); Write(zip, xml);
        }
        await SpreadsheetOutputAssertions.Inspect(stream.ToArray(), path =>
        { Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "single-calculation")); Assert.Empty(ContentExpectations.Check(path, Expectations, "single-content")); });
    }

    [Fact]
    public async Task AChangedStaleCacheFailsContentWithoutChangingCalculationIntent()
    {
        var bytes = fixture.CopyOutput(); using var stream = new MemoryStream(bytes.Length * 2); stream.Write(bytes);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            xml.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D1").Element(S + "v")?.SetValue("9"); Write(zip, xml);
        }
        await SpreadsheetOutputAssertions.Inspect(stream.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expectations, "single-calculation")); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "single-content")); });
    }

    [Fact]
    public Task EveryAdmissionAndCancellationRefundsTheSharedMatchingOwners()
        => ConversionAdmissionAssertions.SweepAsync(fixture.CopyInput(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);

    [Fact]
    public async Task NamedCriteriaAndIndependentCellsDoNotShareArrayBindingState()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:named-expressions><table:named-expression table:name="Matches" table:expression="of:=COUNTIF([$Data.$A$1:.$A$2];25)"/></table:named-expressions>
            <table:table table:name="Data"><table:table-row>
            <table:table-cell office:value-type="float" office:value="25"/>
            <table:table-cell table:formula="of:=Matches" office:value-type="float" office:value="999"/>
            <table:table-cell table:formula="of:=COUNTIF([.A1:.A2];25)" office:value-type="float" office:value="999"/>
            <table:table-cell table:formula="of:=1+2" office:value-type="float" office:value="999"/>
            </table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cells = SpreadsheetFormulaTests.Cells(zip);
        Assert.Null(cells[1].Element(S + "f")?.Attribute("t")); Assert.Equal("array", cells[2].Element(S + "f")?.Attribute("t")?.Value); Assert.Null(cells[3].Element(S + "f")?.Attribute("t"));
        Assert.StartsWith("SUMPRODUCT(", SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").Single().Value);
        await SpreadsheetFormulaTests.Validate(output);
    }

    private static void Write(ZipArchive zip, XDocument xml)
    { zip.GetEntry("xl/worksheets/sheet1.xml")?.Delete(); using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); xml.Save(stream); }
}
