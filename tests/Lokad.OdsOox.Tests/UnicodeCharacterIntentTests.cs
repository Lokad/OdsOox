using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class UnicodeCharacterFixture() : SemanticFeatureFixture("unichar.ods.xml",
    "features/unichar-expectations.json", ["content", "calculations"]);

public sealed class UnicodeCharacterIntentTests(UnicodeCharacterFixture fixture) : IClassFixture<UnicodeCharacterFixture>
{
    [Theory]
    [InlineData("B1", "cached", "other cache", "content")]
    [InlineData("B1", ",A1,", ",65,", "calculations")]
    [InlineData("B3", ")*1024", ")*512", "calculations")]
    [InlineData("B6", "INDEX(A6:A7,1,1)", "INDEX(A6:A7,2,1)", "calculations")]
    [InlineData("B11", "\" tail\"", "\" suffix\"", "calculations")]
    public Task SavedValuesAndLiveCharactersHaveIndependentChecks(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);

    [Fact]
    public async Task ConcatenateRetains255ArgumentsAndOneScope()
    {
        var empty = Enumerable.Repeat("\"\"", 253).ToArray();
        var source = "of:=UNICODE(CONCATENATE(UNICHAR(55296);UNICHAR(56320);" + string.Join(';', empty) + "))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(source, "float", "65536"), "");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true))
        {
            var s = SpreadsheetPrintTests.S;
            var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(s + "f");
            Assert.NotNull(formula);
            Assert.Equal(2, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
            Assert.Contains("," + string.Join(',', empty) + ")", formula.Value, StringComparison.Ordinal);
            Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "sheet"));
        }
        await SpreadsheetFormulaTests.Validate(output);
    }
}
