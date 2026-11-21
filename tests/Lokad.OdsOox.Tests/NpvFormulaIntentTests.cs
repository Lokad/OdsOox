using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class NpvFormulaFixture() : SemanticFeatureFixture("npv-formulas.ods.xml",
    "features/npv-formulas-expectations.json", ["content", "bindings"]);

public sealed class NpvFormulaIntentTests(NpvFormulaFixture fixture) : IClassFixture<NpvFormulaFixture>
{
    [Theory]
    [InlineData("B1", ",A1,", ",A2,", "bindings", "content")]
    [InlineData("D1", "'Payments'!$B$1:$B$3", "'Payments'!$B$2:$B$3", "bindings", "content")]
    [InlineData("D3", ",A5,", ",A6,", "bindings", "content")]
    [InlineData("B1", "121.3696", "0", "content", "bindings")]
    public Task SavedValuesAndLiveReferencesHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);

    [Fact]
    public async Task FullArgumentCountFitsASingleCellFormula()
    {
        var arity = "of:=NPV(0.25;" + string.Join(';', Enumerable.Repeat("1", 254)) + ")";
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(arity, "float", "4"), "");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package));
        var formula = Assert.IsType<XElement>(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.InRange(formula.Value.Length, 1, 8192);
    }

    [Fact]
    public async Task OversizedAreaKeepsTheSavedValueWhenOmissionIsAllowed()
    {
        var authored = SpreadsheetFormulaTests.Cell("of:=NPV(0.1;[.B14:.C524302])", "float", "123");
        using var strict = SpreadsheetFormulaTests.Input(authored, "");
        using var discarded = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var refusal = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(strict, discarded, budget, refusal, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("1048576 cells", Assert.Single(refusal.Diagnostics).Message, StringComparison.Ordinal);

        using var lossy = SpreadsheetFormulaTests.Input(authored, "");
        using var output = new MemoryStream();
        var omission = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, omission, CancellationToken.None);
        Assert.Contains("1048576 cells", Assert.Single(omission.Diagnostics).Message, StringComparison.Ordinal);
        output.Position = 0;
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package));
        var s = SpreadsheetPrintTests.S;
        Assert.Null(cell.Element(s + "f"));
        Assert.Equal("123", cell.Element(s + "v")?.Value);
    }
}
