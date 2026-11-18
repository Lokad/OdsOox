using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DaysFixture() : SemanticFeatureFixture(
    "day-differences.ods.xml", "features/day-differences-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetDaysTests(DaysFixture fixture) : IClassFixture<DaysFixture>
{
    private const string Sheet = "xl/worksheets/sheet1.xml";

    [Theory]
    [InlineData("reverse")]
    [InlineData("fraction")]
    [InlineData("epoch")]
    [InlineData("error")]
    [InlineData("live-part")]
    public Task WrongCalculationFailsWithOriginalContentIntact(string change) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var ns = SpreadsheetPrintTests.S;
            var xml = SpreadsheetFormulaTests.Read(zip, Sheet);
            var address = change switch { "epoch" => "D5", "error" => "D13", _ => "D1" };
            var formula = xml.Descendants(ns + "c").Single(cell => (string?)cell.Attribute("r") == address).Element(ns + "f")
                ?? throw new InvalidDataException("Missing DAYS formula.");
            var before = formula.Value;
            formula.Value = change switch
            {
                "reverse" => "-(" + before + ")",
                "fraction" => "TRUNC(" + before + ")",
                "epoch" => "DATEVALUE(B5)-DATEVALUE(C5)",
                "error" => "IFERROR(" + before + ",0)",
                _ => before.Replace("B1,", "B2,", StringComparison.Ordinal)
            };
            Assert.NotEqual(before, formula.Value);
            if (change == "live-part")
            { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", Sheet, "xl/worksheets/active.xml", "worksheet", xml); }
            else { Write(zip, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "calculations"));
    });

    [Fact]
    public Task WrongSavedNumberFailsContentWithoutChangingCalculation() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var ns = SpreadsheetPrintTests.S;
            var xml = SpreadsheetFormulaTests.Read(zip, Sheet);
            var cache = xml.Descendants(ns + "c").Single(cell => (string?)cell.Attribute("r") == "D1").Element(ns + "v")
                ?? throw new InvalidDataException("Missing DAYS cache.");
            cache.Value = "1.25";
            Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "calculations"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    private static void Write(ZipArchive zip, XDocument xml)
    {
        zip.GetEntry(Sheet)?.Delete();
        using var output = zip.CreateEntry(Sheet).Open();
        xml.Save(output);
    }
}

public sealed class SpreadsheetDaysBoundaryTests
{
    [Theory]
    [InlineData("DAYS()")]
    [InlineData("DAYS(1)")]
    [InlineData("DAYS(;1)")]
    [InlineData("DAYS(1;)")]
    [InlineData("DAYS(1;2;3)")]
    public async Task MalformedArgumentsFailUnderBothPolicies(string formula)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task AreaArgumentRequiresLossPermission()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=DAYS([.B1:.B2];1)", "float", "987.125"), "");
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, strict, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        source.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
        Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("987.125", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
    }

    [Fact]
    public async Task RefusalAndCancellationRefundBothOperandBindings()
    {
        using var source = SpreadsheetFormulaTests.Input(
            SpreadsheetFormulaTests.Cell("of:=DAYS(\"1900-03-01\";60.75)", "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }
}
